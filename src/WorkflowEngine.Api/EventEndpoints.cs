using System.Text.Json;
using System.Text.Json.Nodes;
using WorkflowEngine.Core;
using WorkflowEngine.Infrastructure;

namespace WorkflowEngine.Api;

internal static class EventEndpoints
{
    /// <summary>The installation key identifies one event source (RN-39).</summary>
    private const string Source = "integration";

    internal sealed record EventRequest(string? Id, string? Type, JsonObject? Data);

    internal static void MapEvents(this WebApplication app)
    {
        // The key is checked before the body is read (CA-30d).
        app.MapPost("/api/events", async (HttpContext context, IConfiguration configuration, IExecutionStore store) =>
        {
            if (!Access.ValidIntegrationKey(context.Request, configuration)) return Results.Unauthorized();
            EventRequest? request = null;
            try { if (context.Request.HasJsonContentType()) request = await context.Request.ReadFromJsonAsync<EventRequest>(context.RequestAborted); }
            catch (JsonException) { }
            return await RegisterAsync(request, request?.Id, store, context.RequestAborted);
        }).AllowAnonymous();

        app.MapPost("/api/events/test", (EventRequest request, IExecutionStore store, CancellationToken ct) =>
            RegisterAsync(request, $"test-{Guid.NewGuid():N}", store, ct)).RequireAuthorization("Edit");

        app.MapGet("/api/samples/activation-reminder", (IConfiguration configuration) => EngineSetup.ReadSample(configuration))
            .RequireAuthorization("Edit");
    }

    private static async Task<IResult> RegisterAsync(EventRequest? request, string? id, IExecutionStore store, CancellationToken cancellation)
    {
        if (!Valid(id) || !Valid(request?.Type))
            return Results.BadRequest(new { error = "Provide a JSON object with id and type (up to 200 characters) and an optional data object." });
        var receipt = await store.RegisterEventAsync(new(Source, id!, request!.Type!, request.Data ?? []), cancellation);
        return Results.Accepted(value: new { id, duplicate = !receipt.Accepted, receipt.Executions });
    }

    private static bool Valid(string? text) => !string.IsNullOrWhiteSpace(text) && text.Length <= 200 && !text.Contains('\0');
}
