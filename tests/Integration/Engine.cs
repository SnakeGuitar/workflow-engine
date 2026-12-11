using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using WorkflowEngine.Api;
using WorkflowEngine.Tests.Support;
using Xunit;

namespace WorkflowEngine.Tests.Integration;

/// <summary>
/// The application with its own PostgreSQL database and a simulator process reached over HTTP (AR-16).
/// TEST_POSTGRES can replace the connection string of the server that holds the test databases.
/// </summary>
public sealed class Engine : IAsyncLifetime
{
    private static readonly string Server = Environment.GetEnvironmentVariable("TEST_POSTGRES")
        ?? "Host=127.0.0.1;Port=5433;Database=workflow_engine;Username=workflow_engine;Password=local-development";

    private readonly string database = $"test_{Guid.NewGuid():N}";
    private readonly List<(ApplicationFactory Root, WebApplicationFactory<Program> App)> apps = [];
    private Process? simulatorProcess;

    public HttpClient Simulator { get; } = new();
    public HttpClient Editor { get; private set; } = null!;
    public string OpenAi { get; set; } = "http://127.0.0.1:1";
    public FakeTimeProvider Clock => apps[^1].Root.Clock;

    public async Task InitializeAsync()
    {
        await AdministerAsync($"CREATE DATABASE {database}");
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();
            Simulator.BaseAddress = new($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");
        }
        var output = AppContext.BaseDirectory.Replace('\\', '/').Replace("/tests/Integration/", "/src/WorkflowEngine.Simulator/");
        var start = new ProcessStartInfo("dotnet", [Path.Combine(output, "WorkflowEngine.Simulator.dll"), "--urls", Simulator.BaseAddress.ToString()])
        {
            WorkingDirectory = output
        };
        simulatorProcess = Process.Start(start)!;
        await EventuallyAsync(async () =>
        {
            try { return (await Simulator.GetAsync("api/messages")).IsSuccessStatusCode; }
            catch (HttpRequestException) { return false; }
        });
        await StartAppAsync();
    }

    /// <summary>Starts another instance on the same database, at the same instant as the previous one.</summary>
    public async Task StartAppAsync(bool blockPrivateNetworks = false)
    {
        var root = new ApplicationFactory();
        if (apps.Count > 0) root.Clock.SetUtcNow(Clock.GetUtcNow());
        var app = root.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:WorkflowDatabase", new NpgsqlConnectionStringBuilder(Server) { Database = database, MaxPoolSize = 30 }.ToString())
            .UseSetting("Simulator:BaseUrl", Simulator.BaseAddress!.ToString())
            .UseSetting("Webhooks:BlockPrivateNetworks", blockPrivateNetworks.ToString())
            .UseSetting("Providers:OpenAI:BaseUrl", OpenAi)
            .UseSetting("IntegrationKey", "test-key")
            .UseSetting("Accounts:0:Username", "editor").UseSetting("Accounts:0:Password", "Editor-2026!").UseSetting("Accounts:0:Role", "Editor")
            .UseSetting("Accounts:1:Username", "reader").UseSetting("Accounts:1:Password", "Reader-2026!").UseSetting("Accounts:1:Role", "Reader")
            .UseSetting("Accounts:2:Username", "editor2").UseSetting("Accounts:2:Password", "Editor-2026!").UseSetting("Accounts:2:Role", "Editor"));
        apps.Add((root, app));
        Editor = await SignInAsync("editor", "Editor-2026!");
    }

    public async Task StopAppsAsync()
    {
        foreach (var (root, app) in apps)
        {
            await app.DisposeAsync();
            await root.DisposeAsync();
        }
    }

    public void Advance(TimeSpan time)
    {
        foreach (var (root, _) in apps) root.Clock.Advance(time);
    }

    public HttpClient Anonymous() => apps[^1].App.CreateClient();

    public async Task<HttpClient> SignInAsync(string username, string password)
    {
        var client = Anonymous();
        (await client.PostAsJsonAsync("/api/session", new { username, password })).EnsureSuccessStatusCode();
        return client;
    }

    public async Task<HttpResponseMessage> SendEventAsync(string id, string type, object data, string? key = "test-key")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/events") { Content = JsonContent.Create(new { id, type, data }) };
        if (key != null) request.Headers.Add("X-Integration-Key", key);
        return await Anonymous().SendAsync(request);
    }

    public async Task<string> ActivateAsync(object diagram, string? id = null)
    {
        var saved = id == null ? await Editor.PostAsJsonAsync("/api/workflows", diagram) : await Editor.PutAsJsonAsync($"/api/workflows/{id}", diagram);
        id ??= (string)(await saved.Content.ReadFromJsonAsync<JsonNode>())!["id"]!;
        var activated = await Editor.PostAsync($"/api/workflows/{id}/activate", null);
        Assert.True(activated.IsSuccessStatusCode, await activated.Content.ReadAsStringAsync());
        return id;
    }

    public async Task<JsonArray> ExecutionsAsync(string query = "") =>
        (await Editor.GetFromJsonAsync<JsonArray>("/api/executions?" + query))!;

    public async Task<JsonArray> MessagesAsync(string service = "") =>
        (await Simulator.GetFromJsonAsync<JsonArray>("api/messages?service=" + service))!;

    /// <summary>Waits until the expected number of executions has the state, and returns the newest one with its history.</summary>
    public async Task<JsonNode> UntilAsync(string state, int count = 1)
    {
        JsonArray found = [];
        await EventuallyAsync(async () => (found = await ExecutionsAsync("state=" + state)).Count == count);
        return (await Editor.GetFromJsonAsync<JsonNode>($"/api/executions/{found[0]!["id"]}"))!;
    }

    public async Task FailAsync(string service, object failure) =>
        (await Simulator.PutAsJsonAsync("api/failures/" + service, failure)).EnsureSuccessStatusCode();

    public static async Task EventuallyAsync(Func<Task<bool>> condition)
    {
        var limit = Stopwatch.StartNew();
        while (!await condition())
        {
            Assert.True(limit.Elapsed < TimeSpan.FromSeconds(40), "The expected result did not happen in 40 seconds.");
            await Task.Delay(100);
        }
    }

    private static async Task AdministerAsync(string command)
    {
        await using var connection = new NpgsqlConnection(Server);
        await connection.OpenAsync();
        await new NpgsqlCommand(command, connection).ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        await StopAppsAsync();
        simulatorProcess?.Kill();
        simulatorProcess?.Dispose();
        Simulator.Dispose();
        await AdministerAsync($"DROP DATABASE IF EXISTS {database} WITH (FORCE)");
    }
}
