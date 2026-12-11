using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkflowEngine.Core;

namespace WorkflowEngine.Infrastructure;

public sealed class PostgresWorkflowStore(WorkflowDatabase db, ServiceRegistry services) : IWorkflowStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static SavedWorkflow View(StoredWorkflow row) => new(row.Id, row.OwnerId, row.State,
        row.Version, JsonSerializer.Deserialize<WorkflowDiagram>(row.Diagram, Json)!);

    public async Task<IReadOnlyList<SavedWorkflow>> ListAsync(CancellationToken cancellation) =>
        (await db.Set<StoredWorkflow>().AsNoTracking().OrderBy(row => row.Id).ToListAsync(cancellation))
        .Select(View).ToArray();

    public async Task<SavedWorkflow?> FindAsync(Guid id, CancellationToken cancellation)
    {
        var row = await db.Set<StoredWorkflow>().AsNoTracking().SingleOrDefaultAsync(w => w.Id == id, cancellation);
        return row == null ? null : View(row);
    }

    public async Task<WorkflowChange> CreateAsync(string ownerId, WorkflowDiagram diagram, CancellationToken cancellation)
    {
        var errors = await services.CheckAsync(ownerId, diagram, false, cancellation);
        if (errors.Count > 0) return new(null, errors);
        var row = new StoredWorkflow { Id = Guid.NewGuid(), OwnerId = ownerId, Diagram = JsonSerializer.Serialize(diagram, Json) };
        db.Add(row);
        await db.SaveChangesAsync(cancellation);
        return new(View(row), []);
    }

    public async Task<IReadOnlyList<string>?> ValidateAsync(Guid id, CancellationToken cancellation) =>
        await FindAsync(id, cancellation) is { } workflow ? (await ActivateAsync(workflow, cancellation)).Errors : null;

    private async Task<Activation> ActivateAsync(SavedWorkflow workflow, CancellationToken cancellation)
    {
        var catalog = await services.CatalogAsync(workflow.OwnerId, cancellation);
        var activation = new WorkflowCompiler(catalog).Activate(workflow.Diagram, workflow.Version);
        var errors = await services.CheckAsync(workflow.OwnerId, workflow.Diagram, true, cancellation);
        return errors.Count == 0 ? activation : new(null, [.. activation.Errors, .. errors]);
    }

    /// <summary>Only the owner changes a workflow whose draft, new diagram or last version uses a connection (CA-100a).</summary>
    private async Task<bool> IsConnectedAsync(StoredWorkflow row, WorkflowDiagram? replacement, CancellationToken cancellation)
    {
        if (View(row).Diagram.Nodes.Concat(replacement?.Nodes ?? []).Any(node => node.ConnectionId != null)) return true;
        var document = await db.Set<StoredVersion>().Where(v => v.WorkflowId == row.Id && v.Number == row.Version)
            .Select(v => v.Document).SingleOrDefaultAsync(cancellation);
        return document != null && JsonSerializer.Deserialize<CompiledDag>(document, Json)!.Nodes.Any(node => node.ConnectionId != null);
    }

    public async Task<WorkflowChange> ChangeAsync(Guid id, string userId, WorkflowDiagram? replacement,
        WorkflowCommand command, CancellationToken cancellation)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation);
        var row = await db.Set<StoredWorkflow>().FromSqlInterpolated(
            $"""SELECT * FROM "Workflows" WHERE "Id" = {id} FOR UPDATE""").SingleOrDefaultAsync(cancellation);
        if (row == null) return new(null, []);
        if (row.OwnerId != userId && await IsConnectedAsync(row, replacement, cancellation)) return new(null, [], Forbidden: true);
        switch (command)
        {
            case WorkflowCommand.Save:
                var errors = await services.CheckAsync(row.OwnerId, replacement!, false, cancellation);
                if (errors.Count > 0) return new(null, errors);
                row.Diagram = JsonSerializer.Serialize(replacement, Json);
                break;
            case WorkflowCommand.Activate:
                var compiled = await ActivateAsync(View(row), cancellation);
                if (compiled.Version == null) return new(null, compiled.Errors);
                row.State = "Active";
                row.Version = compiled.Version.Number;
                db.Add(new StoredVersion { WorkflowId = id, Number = row.Version,
                    Document = JsonSerializer.Serialize(compiled.Version.Document, Json) });
                break;
            case WorkflowCommand.Deactivate:
                if (row.State != "Active") return new(null, ["Only active workflows can be deactivated."]);
                row.State = "Inactive";
                break;
        }
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        return new(View(row), []);
    }
}
