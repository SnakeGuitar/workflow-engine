using System.Text.Json.Nodes;
using Xunit;

namespace WorkflowEngine.Tests.Integration;

/// <summary>The installed incident (RF-103) and purchase (RF-104) examples, end to end through the simulator.</summary>
public class PlaceAndOrderTests : IAsyncLifetime
{
    private readonly Engine engine = new();
    public Task InitializeAsync() => engine.InitializeAsync();
    public Task DisposeAsync() => engine.DisposeAsync();

    [Theory]
    [InlineData(19.5411, -96.9271, "security", "sms", "+1 555 0110", "Main building")]
    [InlineData(19.5437, -96.9270, "event", "email", "events@example.com", "Event in Campus")]
    [InlineData(19.5500, -96.9270, "security", "email", "security@example.com", "Report outside campus")]
    public async Task IncidentExampleRoutesByZoneAndKind(double latitude, double longitude, string kind,
        string service, string destination, string expected)
    {
        await engine.SendEventAsync("1", "incident.reported", new { latitude, longitude, kind, description = "Broken window" });
        var history = await engine.UntilAsync("Completed");
        var message = Assert.Single(await engine.MessagesAsync());
        Assert.Equal(service, (string?)message!["service"]);
        Assert.Equal(destination, (string?)message["destination"]);
        Assert.Contains(expected, message["content"]!.ToJsonString());
        var zone = history["steps"]!.AsArray().Single(step => (string?)step!["node"] == "zone")!;
        Assert.Equal("Success", (string?)zone["result"]);
        if (service == "sms")
            Assert.Contains("https://www.google.com/maps?q=19.5411,-96.9271", (string?)message["content"]!["text"]);
    }

    [Fact]
    public async Task CoordinatesOffTheMapFailWithoutRetrying()
    {
        await engine.SendEventAsync("1", "incident.reported", new { latitude = 120, longitude = 0, kind = "security" });
        var history = await engine.UntilAsync("Failed");
        Assert.Contains("latitude", (string?)history["steps"]![1]!["error"]);
        Assert.Empty(await engine.MessagesAsync());
    }

    [Fact]
    public async Task PurchaseExampleCreatesOneOrderTicketAndConfirmation()
    {
        await engine.SendEventAsync("1", "purchase.requested",
            new { customer = "Ana", items = "2 coffees", address = "Av. Xalapa 100", email = "ana@example.com" });
        var history = await engine.UntilAsync("Completed");
        var order = Assert.Single(await engine.MessagesAsync("orders"))!;
        Assert.Equal("Ana", (string?)order["destination"]);
        Assert.Equal("ORD-0001", (string?)order["content"]!["orderId"]);
        var email = Assert.Single(await engine.MessagesAsync("email"))!;
        Assert.Equal("ana@example.com", (string?)email["destination"]);
        Assert.Equal("Order ORD-0001 confirmed", (string?)email["content"]!["subject"]);
        Assert.Equal("ticket.docx", (string?)Assert.Single(history["artifacts"]!.AsArray())!["fileName"]);
    }

    /// <summary>A lost answer is retried with the same reference, so the order service keeps one order (RN-06).</summary>
    [Fact]
    public async Task RetriedOrderKeepsItsNumber()
    {
        await engine.FailAsync("orders", new { kind = "late", seconds = 12, remaining = 1 });
        await engine.SendEventAsync("1", "purchase.requested",
            new { customer = "Ana", items = "Bread", address = "Av. Xalapa 100", email = "ana@example.com" });
        Assert.Contains("10 seconds", (string?)(await engine.UntilAsync("Waiting"))["steps"]![1]!["error"]);
        engine.Advance(TimeSpan.FromMinutes(1));
        await engine.UntilAsync("Completed");
        Assert.Single(await engine.MessagesAsync("orders"));
        Assert.Equal("Order ORD-0001 confirmed", (string?)Assert.Single(await engine.MessagesAsync("email"))!["content"]!["subject"]);
    }
}
