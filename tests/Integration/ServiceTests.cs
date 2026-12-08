using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Xunit;

namespace WorkflowEngine.Tests.Integration;

public class ServiceTests : IAsyncLifetime
{
    private const string Marker = "marker-7f3a";
    private readonly Engine engine = new();
    private readonly List<(string Method, string Path, string? Key, JsonNode? Body)> calls = [];
    private WebApplication provider = null!;
    private string answer = """{"choices":[{"message":{"content":"Two shirts"}}],"contact":{"id":77}}""";
    private bool drop;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        provider = builder.Build();
        provider.Urls.Add("http://127.0.0.1:0");
        provider.Run(async context =>
        {
            var text = await new StreamReader(context.Request.Body).ReadToEndAsync();
            lock (calls) calls.Add((context.Request.Method, context.Request.Path + context.Request.QueryString,
                (string?)context.Request.Headers.Authorization ?? context.Request.Headers["X-Api-Key"], text == "" ? null : JsonNode.Parse(text)));
            if (drop) context.Abort();
            else await context.Response.WriteAsync(answer);
        });
        await provider.StartAsync();
        engine.OpenAi = provider.Urls.Single();
        await engine.InitializeAsync();
    }

    public async Task DisposeAsync()
    {
        await engine.DisposeAsync();
        await provider.DisposeAsync();
    }

    private async Task<string> ConnectAsync(HttpClient editor, string provider, string? header = null, string? address = null)
    {
        var response = await editor.PostAsJsonAsync("/api/connections",
            new { provider, name = provider, baseUrl = address ?? this.provider.Urls.Single(), headerName = header, credential = Marker });
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, text);
        Assert.DoesNotContain(Marker, text);
        return (string)JsonNode.Parse(text)!["id"]!;
    }

    private static object Diagram(string eventType, string? trigger, params (string Id, string Operation, string? Connection, object Parameters)[] actions) => new
    {
        nodes = actions.Select(a => (object)new { id = a.Id, type = "Action", operation = a.Operation, connectionId = a.Connection, parameters = a.Parameters })
            .Prepend(new { id = "start", type = "Event", connectionId = trigger, parameters = new { eventType } }),
        edges = actions.Select((a, i) => new { source = i == 0 ? "start" : actions[i - 1].Id, target = a.Id })
    };

    private static (string, string, string?, object) Summary(string connection) =>
        ("summary", "openai.summarize", connection, new { items = "{event.items}", instructions = "Summarize", model = "test-model" });

    private async Task<HttpStatusCode> NotifyAsync(string connection, string order, string key = Marker)
    {
        var body = Encoding.UTF8.GetBytes($$"""{"id": {{order}}, "line_items": [{"title": "Shirt", "quantity": 2, "price": "9.50"}]}""");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/hooks/{connection}") { Content = new ByteArrayContent(body) };
        request.Headers.Add("X-Shopify-Topic", "orders/create");
        request.Headers.Add("X-Shopify-Hmac-Sha256", Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), body)));
        return (await engine.Anonymous().SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task OrderIsSummarizedIntoADocumentOnlyForItsStore()
    {
        string a = await ConnectAsync(engine.Editor, "shopify"), b = await ConnectAsync(engine.Editor, "shopify");
        var openAi = await ConnectAsync(engine.Editor, "openai");
        foreach (var store in new[] { a, b })
            await engine.ActivateAsync(Diagram("shopify.order.created", store, Summary(openAi), ("document", "local.document", null,
                new { format = "docx", title = "Order {event.orderId}", content = "{nodes.summary.response.text}" })));

        Assert.Equal(HttpStatusCode.Unauthorized, await NotifyAsync(a, "1", "wrong"));
        await engine.SendEventAsync("1", "shopify.order.created", new { orderId = "1", items = "x" });
        Assert.Empty(await engine.ExecutionsAsync());
        Assert.Equal(HttpStatusCode.OK, await NotifyAsync(a, "1001"));
        Assert.Equal(HttpStatusCode.OK, await NotifyAsync(a, "1001"));
        var history = await engine.UntilAsync("Completed");
        Assert.Single(await engine.ExecutionsAsync());
        Assert.DoesNotContain(Marker, history.ToJsonString());
        var call = Assert.Single(calls);
        Assert.Equal(("POST", "/v1/chat/completions", "Bearer " + Marker), (call.Method, call.Path, call.Key));
        Assert.Contains("Shirt", (string)call.Body!["messages"]![1]!["content"]!);

        var file = history["artifacts"]![0]!;
        var bytes = await engine.Editor.GetByteArrayAsync($"/api/artifacts/{file["id"]}");
        Assert.Equal(((long)file["size"]!, (string)file["sha256"]!), (bytes.LongLength, Convert.ToHexStringLower(SHA256.HashData(bytes))));
        var reader = await engine.SignInAsync("reader", "Reader-2026!");
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"/api/artifacts/{file["id"]}")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, await NotifyAsync(b, "1001"));
        await engine.UntilAsync("Completed", 2);
        await engine.Editor.DeleteAsync($"/api/connections/{a}");
        Assert.Equal(HttpStatusCode.Unauthorized, await NotifyAsync(a, "1002"));
    }

    [Fact]
    public async Task CustomOperationKeepsItsActivatedVersion()
    {
        var crm = await ConnectAsync(engine.Editor, "crm", "X-Api-Key");
        object Descriptor(string path) => new
        {
            name = "crm.save", version = "", provider = "crm", method = "PUT", path, body = "{\"name\": \"{input.name}\"}",
            inputs = new[] { "name" }, outputs = new { contact = "contact.id" }
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await engine.Editor.PostAsJsonAsync("/api/operations", Descriptor("/people/{input.other}"))).StatusCode);
        (await engine.Editor.PostAsJsonAsync("/api/operations", Descriptor("/people/{input.name}"))).EnsureSuccessStatusCode();
        await engine.ActivateAsync(Diagram("lead", null, ("save", "crm.save", crm, new { name = "{event.name}" }),
            ("tell", "Send SMS", null, new { phone = "1", text = "Contact {nodes.save.response.contact}" })));
        (await engine.Editor.PostAsJsonAsync("/api/operations", Descriptor("/new"))).EnsureSuccessStatusCode();
        await engine.SendEventAsync("1", "lead", new { name = "Ana \"A\" / B" });
        await engine.UntilAsync("Completed");
        var call = Assert.Single(calls);
        Assert.Equal(("PUT", Marker, "Ana \"A\" / B"), (call.Method, call.Key, (string)call.Body!["name"]!));
        Assert.StartsWith("/people/Ana", call.Path);
        Assert.Equal("Contact 77", (string?)Assert.Single(await engine.MessagesAsync())!["content"]!["text"]);

        await engine.SendEventAsync("2", "lead", new { name = ".." });
        await engine.UntilAsync("Failed");
        Assert.Single(calls);
    }

    [Fact]
    public async Task ConnectedWorkflowsBelongToTheirOwner()
    {
        var openAi = await ConnectAsync(engine.Editor, "openai");
        var diagram = Diagram("lead", null, Summary(openAi));
        var id = await engine.ActivateAsync(diagram);
        var other = await engine.SignInAsync("editor2", "Editor-2026!");
        Assert.Equal("[]", await other.GetStringAsync("/api/connections"));
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/connections/{openAi}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await other.PostAsJsonAsync("/api/workflows", diagram)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync($"/api/workflows/{id}", Diagram("lead", null))).StatusCode);
        foreach (var command in new[] { "activate", "deactivate" })
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsync($"/api/workflows/{id}/{command}", null)).StatusCode);
        await other.PostAsJsonAsync("/api/events/test", new { type = "lead", data = new { items = "x" } });
        Assert.Empty(await engine.ExecutionsAsync());
        var reader = await engine.SignInAsync("reader", "Reader-2026!");
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync("/api/connections")).StatusCode);

        await engine.Editor.DeleteAsync($"/api/connections/{openAi}");
        var rejected = await engine.Editor.PostAsync($"/api/workflows/{id}/activate", null);
        Assert.Contains("summary: the connection was revoked", await rejected.Content.ReadAsStringAsync());
        await engine.SendEventAsync("1", "lead", new { items = "x" });
        await engine.UntilAsync("Failed");
        Assert.Empty(calls);
    }

    [Fact]
    public async Task LostAnswerIsNeverRepeated()
    {
        drop = true;
        var openAi = await ConnectAsync(engine.Editor, "openai");
        await engine.ActivateAsync(Diagram("lead", null, Summary(openAi)));
        await engine.SendEventAsync("1", "lead", new { items = "x" });
        Assert.Equal("delivery_uncertain", (string?)(await engine.UntilAsync("Failed"))["steps"]![1]!["error"]);
        Assert.Single(calls);
    }

    [Fact]
    public async Task UnreachableServiceIsRetried()
    {
        var closed = await ConnectAsync(engine.Editor, "crm", "X-Api-Key", "http://127.0.0.1:1");
        await engine.Editor.PostAsJsonAsync("/api/operations", new
        {
            name = "crm.ping", version = "", provider = "crm", method = "GET", path = "/", inputs = Array.Empty<string>(), outputs = new { }
        });
        await engine.ActivateAsync(Diagram("lead", null, ("ping", "crm.ping", closed, new { })));
        await engine.SendEventAsync("1", "lead", new { });
        Assert.Contains("could not be reached", (string?)(await engine.UntilAsync("Waiting"))["steps"]![1]!["error"]);
    }

    [Fact]
    public async Task UnknownOutputsAreRejected()
    {
        var openAi = await ConnectAsync(engine.Editor, "openai");
        var saved = await engine.Editor.PostAsJsonAsync("/api/workflows", Diagram("lead", null, Summary(openAi),
            ("tell", "Send SMS", null, new { phone = "1", text = "{nodes.summary.response.other}" })));
        var id = (await saved.Content.ReadFromJsonAsync<JsonNode>())!["id"];
        var response = await engine.Editor.PostAsync($"/api/workflows/{id}/activate", null);
        Assert.Contains("tell: unknown output nodes.summary.response.other", await response.Content.ReadAsStringAsync());
    }
}
