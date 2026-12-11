using System.Text.Json;
using System.Text.Json.Nodes;
using WorkflowEngine.Core;
using WorkflowEngine.Infrastructure;
using Xunit;

namespace WorkflowEngine.Tests.Unit;

/// <summary>Check zone (RF-103) and Create order (RF-104).</summary>
public class PlaceAndOrderTests
{
    private const string Zones = "Main building, 19.5410, -96.9270, 120\nCampus, 19.5410, -96.9270, 600";

    [Fact]
    public void DistanceMatchesKnownCities()
    {
        // Xalapa to Mexico City is about 240 km in a straight line.
        var meters = GeoZones.Distance(19.5438, -96.9102, 19.4326, -99.1332);
        Assert.InRange(meters, 230_000, 240_000);
        Assert.Equal(0, GeoZones.Distance(10, 20, 10, 20), 6);
    }

    [Theory]
    [InlineData(19.5411, -96.9271, "Main building", true)]
    [InlineData(19.5437, -96.9270, "Campus", true)]
    [InlineData(19.5500, -96.9270, GeoZones.Outside, false)]
    public void FirstZoneThatHoldsThePointWins(double latitude, double longitude, string zone, bool inside)
    {
        var match = GeoZones.Locate(latitude, longitude, GeoZones.Parse(Zones));
        Assert.Equal(zone, match.Zone);
        Assert.Equal(inside, match.Inside);
        Assert.Equal("Main building", match.Nearest);
    }

    [Fact]
    public void OutsideReportsTheNearestZoneAndAMapLink()
    {
        var match = GeoZones.Locate(19.55, -96.927, GeoZones.Parse(Zones));
        Assert.InRange(match.DistanceMeters, 990, 1010);
        Assert.Equal("https://www.google.com/maps?q=19.55,-96.927", match.MapUrl);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Campus, 19.5, -96.9")]
    [InlineData("Campus, 91, -96.9, 100")]
    [InlineData("Campus, 19.5, -181, 100")]
    [InlineData("Campus, 19.5, -96.9, 0")]
    [InlineData("outside, 19.5, -96.9, 100")]
    public void MalformedZonesAreRejected(string zones) => Assert.Throws<FormatException>(() => GeoZones.Parse(zones));

    [Fact]
    public void ValidatorChecksWrittenCoordinatesAndZones()
    {
        var errors = Validate("Check zone", new { latitude = "95", longitude = "{event.longitude}", zones = "Campus, 19.5, -96.9" });
        Assert.Contains("zone: latitude must be a number from -90 to 90", errors);
        Assert.Contains(errors, error => error.StartsWith("zone: Zone line 1"));
        Assert.DoesNotContain(errors, error => error.StartsWith("zone: longitude"));
        Assert.Empty(Validate("Check zone", new { latitude = "{event.latitude}", longitude = "-96.9", zones = Zones }));
    }

    [Fact]
    public void CreateOrderNeedsCustomerItemsAndAddress()
    {
        var errors = Validate("Create order", new { customer = "{event.customer}", items = "" });
        Assert.Equal(["zone: missing items", "zone: missing address"], errors);
    }

    [Theory]
    [InlineData("incident-alert.json")]
    [InlineData("purchase-order.json")]
    public void ExamplesAreValid(string file)
    {
        var path = Path.Combine(AppContext.BaseDirectory.Split("/tests/")[0].Split("\\tests\\")[0], "samples", file);
        var diagram = JsonSerializer.Deserialize<WorkflowDiagram>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Empty(new WorkflowValidator(OperationCatalog.BuiltIn).Validate(diagram));
    }

    [Fact]
    public async Task CheckZoneStoresWhereThePointFalls()
    {
        var node = new CompiledNode("zone", "Action", JsonSerializer.SerializeToElement(new { }), "Check zone", "1", "", null);
        var result = await new CheckZoneAction().ExecuteAsync(
            new JsonObject { ["latitude"] = "19.5411", ["longitude"] = "-96.9271", ["zones"] = Zones },
            new(Guid.NewGuid(), Guid.NewGuid(), node), CancellationToken.None);
        Assert.Equal(ActionOutcome.Success, result.Outcome);
        Assert.Equal("Main building", (string?)result.Response!["zone"]);
        Assert.True((bool)result.Response["inside"]!);
    }

    private static IReadOnlyList<string> Validate(string operation, object parameters)
    {
        WorkflowDiagram diagram = new(
            [new("start", "Event", JsonSerializer.SerializeToElement(new { eventType = "test" })),
             new("zone", "Action", JsonSerializer.SerializeToElement(parameters), Operation: operation)],
            [new("start", "zone")]);
        return new WorkflowValidator(OperationCatalog.BuiltIn).Validate(diagram).ToList();
    }
}
