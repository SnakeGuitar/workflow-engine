using System.Security.Claims;
using WorkflowEngine.Core;

namespace WorkflowEngine.Api;

internal static class ExecutionEndpoints
{
    internal static void MapExecutions(this WebApplication app)
    {
        var group = app.MapGroup("/api/executions").RequireAuthorization("Read");
        // Latest 100, optionally of one workflow or state (CA-12b).
        group.MapGet("/", (Guid? workflowId, ExecutionState? state, IExecutionStore store, CancellationToken ct) =>
            store.ListAsync(workflowId, state, ct));
        group.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, IExecutionStore store, CancellationToken ct) =>
            await store.FindAsync(id, user.Id(), ct) is { } history ? Results.Ok(history) : Results.NotFound());
    }
}
