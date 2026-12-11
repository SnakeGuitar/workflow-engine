using System.Security.Claims;
using System.Text.Json;
using WorkflowEngine.Core;

namespace WorkflowEngine.Api;

internal static class WorkflowEndpoints
{
    internal static void MapWorkflows(this WebApplication app)
    {
        var group = app.MapGroup("/api/workflows");
        group.MapGet("/", (IWorkflowStore store, CancellationToken ct) => store.ListAsync(ct)).RequireAuthorization("Read");
        group.MapGet("/{id:guid}", async (Guid id, IWorkflowStore store, CancellationToken ct) =>
            await store.FindAsync(id, ct) is { } row ? Results.Ok(row) : Results.NotFound()).RequireAuthorization("Read");

        group.MapPost("/", async (WorkflowDiagram diagram, ClaimsPrincipal user, IWorkflowStore store, CancellationToken ct) =>
        {
            if (CheckShape(diagram) is { } invalid) return invalid;
            var change = await store.CreateAsync(user.Id(), diagram, ct);
            return change.Workflow is { } row ? Results.Created($"/api/workflows/{row.Id}", row) : Respond(change);
        }).RequireAuthorization("Edit");
        group.MapPut("/{id:guid}", async (Guid id, WorkflowDiagram diagram, ClaimsPrincipal user, IWorkflowStore store,
            CancellationToken ct) =>
            CheckShape(diagram) ?? Respond(await store.ChangeAsync(id, user.Id(), diagram, WorkflowCommand.Save, ct))).RequireAuthorization("Edit");
        group.MapPost("/{id:guid}/validate", async (Guid id, IWorkflowStore store, CancellationToken ct) =>
            await store.ValidateAsync(id, ct) is { } errors ? Results.Ok(new { errors }) : Results.NotFound())
            .RequireAuthorization("Edit");
        group.MapPost("/{id:guid}/activate", async (Guid id, ClaimsPrincipal user, IWorkflowStore store, CancellationToken ct) =>
            Respond(await store.ChangeAsync(id, user.Id(), null, WorkflowCommand.Activate, ct))).RequireAuthorization("Edit");
        group.MapPost("/{id:guid}/deactivate", async (Guid id, ClaimsPrincipal user, IWorkflowStore store, CancellationToken ct) =>
            Respond(await store.ChangeAsync(id, user.Id(), null, WorkflowCommand.Deactivate, ct))).RequireAuthorization("Edit");
    }

    private static IResult? CheckShape(WorkflowDiagram diagram)
    {
        if (diagram.Nodes == null || diagram.Edges == null || diagram.Edges.Any(e => e == null))
            return Results.BadRequest(new { error = "Provide arrays of nodes and edges." });
        if (diagram.Name?.Length > 80)
            return Results.BadRequest(new { error = "Use a name of at most 80 characters." });
        foreach (var node in diagram.Nodes)
        {
            if (node == null || !WorkflowValidator.Supports(node.Type))
                return Results.BadRequest(new { error = $"{node?.Id}: unsupported node type" });
            if (node.Parameters.ValueKind != JsonValueKind.Object)
                return Results.BadRequest(new { error = $"{node.Id}: expected a parameters object" });
        }
        return null;
    }

    private static IResult Respond(WorkflowChange change) => change.Forbidden
        ? Results.Json(new { error = "Only the owner can change a workflow that uses personal connections." }, statusCode: 403)
        : change.Errors.Count != 0
        ? Results.BadRequest(new { change.Errors }) : change.Workflow == null ? Results.NotFound() : Results.Ok(change.Workflow);
}
