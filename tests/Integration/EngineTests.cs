using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace WorkflowEngine.Tests.Integration;

public class EngineTests : IAsyncLifetime
{
    private readonly Engine engine = new();
    public Task InitializeAsync() => engine.InitializeAsync();
    public Task DisposeAsync() => engine.DisposeAsync();

    private static object Sms(string text = "Hello {event.name}", string type = "greet", int? wait = null) => new
    {
        nodes = new object?[]
        {
            new { id = "start", type = "Event", parameters = new { eventType = type } },
            wait == null ? null : new { id = "wait", type = "Timer", parameters = new { durationSeconds = wait } },
            new { id = "send", type = "Action", operation = "Send SMS", parameters = new { phone = "123", text } }
        }.Where(node => node != null),
        edges = wait == null ? new[] { new { source = "start", target = "send" } }
            : [new { source = "start", target = "wait" }, new { source = "wait", target = "send" }]
    };

    private object Webhook(string url) => new
    {
        nodes = new object[]
        {
            new { id = "start", type = "Event", parameters = new { eventType = "greet" } },
            new { id = "call", type = "Action", operation = "Call webhook", parameters = new { url, headers = new { Authorization = "hidden-value" }, body = "{\"user\": \"{event.name}\"}" } }
        },
        edges = new[] { new { source = "start", target = "call" } }
    };

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 1)]
    public async Task InstalledExampleRemindsOnlyInactiveUsers(bool active, int messages)
    {
        await engine.Simulator.PutAsJsonAsync("api/answers", new { path = "/account-status", status = 200, body = new { active } });
        await engine.SendEventAsync("1", "user.registered", new { userId = "42", email = "ana@example.com" });
        await engine.UntilAsync("Waiting");
        engine.Advance(TimeSpan.FromMinutes(119));
        await Task.Delay(1500);
        Assert.Empty(await engine.MessagesAsync());
        engine.Advance(TimeSpan.FromMinutes(1));
        var history = await engine.UntilAsync("Completed");
        Assert.Equal(messages, (await engine.MessagesAsync()).Count);
        Assert.Equal("42", (string?)(await engine.MessagesAsync("http"))[0]!["content"]!["userId"]);
        if (!active) Assert.Equal("ana@example.com", (string?)(await engine.MessagesAsync("email"))[0]!["destination"]);
        Assert.Equal(["Running", "Waiting", "Running", "Completed"], history["changes"]!.AsArray().Select(c => (string)c!["target"]!));
        Assert.Equal(TimeSpan.FromHours(2), (DateTimeOffset)history["steps"]![1]!["finishedAt"]! - (DateTimeOffset)history["steps"]![1]!["startedAt"]!);
    }

    [Fact]
    public async Task RetriesFollowTheScheduleAndDeliverOnce()
    {
        await engine.ActivateAsync(Sms());
        await engine.FailAsync("sms", new { kind = "network", remaining = 2 });
        await engine.SendEventAsync("1", "greet", new { name = "Ana" });
        foreach (var minutes in new[] { 1, 5 })
        {
            var waiting = await engine.UntilAsync("Waiting");
            Assert.Equal(engine.Clock.GetUtcNow().AddMinutes(minutes), (DateTimeOffset)waiting["execution"]!["dueAt"]!);
            engine.Advance(TimeSpan.FromMinutes(minutes));
            await Engine.EventuallyAsync(async () => (await engine.ExecutionsAsync("state=Completed")).Count == 1
                || (await engine.ExecutionsAsync("state=Waiting")).Any(e => (DateTimeOffset)e!["dueAt"]! > engine.Clock.GetUtcNow()));
        }
        var history = await engine.UntilAsync("Completed");
        Assert.Equal(["Error", "Error", "Success"], history["steps"]!.AsArray().Skip(1).Select(s => (string)s!["result"]!));
        Assert.Equal(3, (int)history["steps"]![3]!["attempt"]!);
        Assert.Equal("Hello Ana", (string?)Assert.Single(await engine.MessagesAsync())!["content"]!["text"]);
    }

    [Fact]
    public async Task ExhaustedRetriesFailAfterFourAttempts()
    {
        await engine.ActivateAsync(Sms());
        await engine.FailAsync("sms", new { kind = "error", status = 503 });
        await engine.SendEventAsync("1", "greet", new { name = "Ana" });
        foreach (var minutes in new[] { 1, 5, 30 })
        {
            await Engine.EventuallyAsync(async () => (await engine.ExecutionsAsync("state=Waiting"))
                .Any(e => (DateTimeOffset)e!["dueAt"]! == engine.Clock.GetUtcNow().AddMinutes(minutes)));
            engine.Advance(TimeSpan.FromMinutes(minutes));
        }
        var history = await engine.UntilAsync("Failed");
        Assert.Equal([1, 2, 3, 4], history["steps"]!.AsArray().Skip(1).Select(s => (int)s!["attempt"]!));
    }

    [Fact]
    public async Task PermanentErrorsAreNotRetried()
    {
        await engine.ActivateAsync(Sms());
        await engine.FailAsync("sms", new { kind = "error", status = 400, remaining = 1 });
        await engine.SendEventAsync("1", "greet", new { name = "Ana" });
        Assert.Contains("400", (string?)(await engine.UntilAsync("Failed"))["steps"]![1]!["error"]);
        // The newest execution comes first in the list.
        engine.Advance(TimeSpan.FromSeconds(1));
        await engine.SendEventAsync("2", "greet", new { other = "Ana" });
        Assert.Contains("event.name", (string?)(await engine.UntilAsync("Failed", 2))["steps"]![1]!["error"]);
        Assert.Empty(await engine.MessagesAsync());
    }

    [Fact]
    public async Task LateAnswerIsRetriedWithoutDuplicates()
    {
        await engine.ActivateAsync(Sms());
        await engine.FailAsync("sms", new { kind = "late", seconds = 12, remaining = 1 });
        await engine.SendEventAsync("1", "greet", new { name = "Ana" });
        Assert.Contains("10 seconds", (string?)(await engine.UntilAsync("Waiting"))["steps"]![1]!["error"]);
        engine.Advance(TimeSpan.FromMinutes(1));
        await engine.UntilAsync("Completed");
        Assert.Single(await engine.MessagesAsync());
    }

    [Fact]
    public async Task EventsAreAuthenticatedAndDeduplicated()
    {
        await engine.ActivateAsync(Sms());
        await engine.ActivateAsync(Sms("Second {event.name}"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await engine.SendEventAsync("1", "greet", new { }, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await engine.SendEventAsync("1", "greet", new { }, "wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await engine.SendEventAsync("0", "unknown", new { })).StatusCode);
        Assert.Empty(await engine.ExecutionsAsync());
        await engine.SendEventAsync("1", "greet", new { name = "Ana" });
        await engine.SendEventAsync("1", "greet", new { name = "Ana" });
        await engine.UntilAsync("Completed", 2);
        Assert.Equal(2, (await engine.ExecutionsAsync()).Count);

        var reader = await engine.SignInAsync("reader", "Reader-2026!");
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/executions")).StatusCode);
        var test = new { type = "greet", data = new { name = "Eva" } };
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync("/api/events/test", test)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync("/simulator/api/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await engine.Anonymous().GetAsync("/simulator/api/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await engine.Anonymous().GetAsync("/api/executions")).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await engine.Editor.PostAsJsonAsync("/api/events/test", test)).StatusCode);
        await engine.UntilAsync("Completed", 4);
        Assert.Equal(4, (await engine.Editor.GetFromJsonAsync<JsonArray>("/simulator/api/messages"))!.Count);
    }

    [Fact]
    public async Task RunningExecutionsKeepTheirVersionAfterARestart()
    {
        var id = await engine.ActivateAsync(Sms("Old", wait: 60));
        await engine.SendEventAsync("1", "greet", new { });
        await engine.UntilAsync("Waiting");
        await engine.ActivateAsync(Sms("New", wait: 60), id);
        await engine.SendEventAsync("2", "greet", new { });
        await engine.UntilAsync("Waiting", 2);
        await engine.Editor.PostAsync($"/api/workflows/{id}/deactivate", null);
        await engine.SendEventAsync("3", "greet", new { });
        await engine.StopAppsAsync();
        await engine.StartAppAsync();
        engine.Clock.Advance(TimeSpan.FromMinutes(2));
        await engine.UntilAsync("Completed", 2);
        Assert.Equal(["New", "Old"], (await engine.MessagesAsync()).Select(m => (string)m!["content"]!["text"]!).Order());
    }

    [Fact]
    public async Task SimultaneousEventsKeepTheirOwnContext()
    {
        await engine.ActivateAsync(Sms());
        await Task.WhenAll(Enumerable.Range(0, 200).Select(n => engine.SendEventAsync($"e{n}", "greet", new { name = $"user{n}" })));
        await Engine.EventuallyAsync(async () => (await engine.MessagesAsync()).Count == 200);
        Assert.Equal(200, (await engine.MessagesAsync()).Select(m => (string)m!["content"]!["text"]!).Distinct().Count());
    }

    [Fact]
    public async Task TwoProcessorsRunEachDueStepOnce()
    {
        await engine.ActivateAsync(Sms("Hi", wait: 600));
        await engine.StartAppAsync();
        await Task.WhenAll(Enumerable.Range(0, 100).Select(n => engine.SendEventAsync($"e{n}", "greet", new { })));
        await engine.UntilAsync("Waiting", 100);
        engine.Advance(TimeSpan.FromMinutes(10));
        await engine.UntilAsync("Completed", 100);
        Assert.Equal(100, (await engine.MessagesAsync()).Count);
        foreach (var execution in await engine.ExecutionsAsync())
        {
            var history = await engine.Editor.GetFromJsonAsync<JsonNode>($"/api/executions/{execution!["id"]}");
            Assert.Equal(["start", "wait", "send"], history!["steps"]!.AsArray().Select(s => (string)s!["node"]!));
        }
    }

    [Fact]
    public async Task WebhooksStayOutOfPrivateNetworksWhenConfigured()
    {
        await engine.StopAppsAsync();
        await engine.StartAppAsync(blockPrivateNetworks: true);
        var id = await engine.ActivateAsync(Webhook("http://localhost:1/x?token=hidden-value"));
        await engine.SendEventAsync("1", "greet", new { name = "Ana" });
        var history = await engine.UntilAsync("Failed");
        Assert.Contains("private network", (string?)history["steps"]![1]!["error"]);
        Assert.DoesNotContain("hidden-value", history.ToJsonString());
        await engine.ActivateAsync(Webhook(engine.Simulator.BaseAddress + "http/allowed"), id);
        await engine.SendEventAsync("2", "greet", new { name = "Ana" });
        await engine.UntilAsync("Completed");
        Assert.Single(await engine.MessagesAsync("http"));
    }
}
