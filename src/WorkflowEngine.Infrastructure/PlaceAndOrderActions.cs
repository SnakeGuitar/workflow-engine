using System.Text.Json.Nodes;
using WorkflowEngine.Core;

namespace WorkflowEngine.Infrastructure;

/// <summary>Tells which zone holds a point, without calling anyone (RF-103).</summary>
public sealed class CheckZoneAction : IAction
{
    public string Name => "Check zone";
    public bool StoresResponse => true;
    public string Summarize(JsonObject parameters) => $"Point {parameters.Text("latitude")}, {parameters.Text("longitude")}";

    public Task<ActionResult> ExecuteAsync(JsonObject parameters, ActionCall call, CancellationToken cancellation)
    {
        if (!GeoZones.TryCoordinate(parameters.Text("latitude"), 90, out var latitude))
            return Failed("The latitude must be a number from -90 to 90.");
        if (!GeoZones.TryCoordinate(parameters.Text("longitude"), 180, out var longitude))
            return Failed("The longitude must be a number from -180 to 180.");
        System.Collections.Immutable.ImmutableArray<Zone> zones;
        try { zones = GeoZones.Parse(parameters.Text("zones")); }
        catch (FormatException error) { return Failed(error.Message); }

        var match = GeoZones.Locate(latitude, longitude, zones);
        return Task.FromResult(new ActionResult(ActionOutcome.Success, Response: new JsonObject
        {
            ["zone"] = match.Zone, ["inside"] = match.Inside, ["nearest"] = match.Nearest,
            ["distanceMeters"] = match.DistanceMeters, ["mapUrl"] = match.MapUrl
        }));
    }

    private static Task<ActionResult> Failed(string error) =>
        Task.FromResult(new ActionResult(ActionOutcome.PermanentFailure, Error: error));
}

/// <summary>Places a purchase with the order service (the simulator), which answers with the order number (RF-104).</summary>
public sealed class CreateOrderAction(ThirdPartyClient client) : IAction
{
    public string Name => "Create order";
    public bool StoresResponse => true;
    public string Summarize(JsonObject parameters) => $"For {parameters.Text("customer")} to {parameters.Text("address")}";

    public Task<ActionResult> ExecuteAsync(JsonObject parameters, ActionCall call, CancellationToken cancellation) =>
        client.SendToSimulatorAsync("orders", new()
        {
            ["customer"] = parameters.Text("customer"), ["items"] = parameters.Text("items"), ["address"] = parameters.Text("address")
        }, call.Reference, cancellation);
}
