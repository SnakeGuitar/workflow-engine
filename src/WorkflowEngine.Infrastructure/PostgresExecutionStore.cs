using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using WorkflowEngine.Core;

namespace WorkflowEngine.Infrastructure;

public sealed class PostgresExecutionStore(WorkflowDatabase db, TimeProvider clock) : IExecutionStore
{
    /// <summary>Longer than the longest step, which is a 10 second call.</summary>
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(60);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<EventReceipt> RegisterEventAsync(IncomingEvent received, CancellationToken cancellation)
    {
        var now = clock.GetUtcNow();
        var data = received.Data.ToJsonString();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation);
        var inserted = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Events" ("Source", "Id", "Type", "Data", "ReceivedAt")
            VALUES ({received.Source}, {received.Id}, {received.Type}, {data}, {now}) ON CONFLICT DO NOTHING
            """, cancellation);
        if (inserted == 0) return new(false, []);

        var versions = await db.Set<StoredVersion>().FromSql($"""
            SELECT v.* FROM "WorkflowVersions" v JOIN "Workflows" w ON w."Id" = v."WorkflowId" AND w."Version" = v."Number"
            WHERE w."State" = 'Active' AND v."Document" @> jsonb_build_object('nodes', jsonb_build_array(
                jsonb_build_object('type', 'Event', 'parameters', jsonb_build_object('eventType', {received.Type}::text))))
            """).AsNoTracking().ToListAsync(cancellation);
        var ids = versions.Select(version => version.WorkflowId).ToArray();
        var owners = await db.Set<StoredWorkflow>().Where(w => ids.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.OwnerId, cancellation);
        versions.RemoveAll(version =>
        {
            var document = Parse(version.Document);
            var source = document.Nodes.Single(n => n.Id == document.StartNode).ConnectionId ?? IncomingEvent.Integration;
            return source != received.Source || (received.Tester != null && received.Tester != owners[version.WorkflowId]
                && document.Nodes.Any(n => n.ConnectionId != null));
        });
        var context = new JsonObject { ["event"] = received.Data.DeepClone(), ["nodes"] = new JsonObject() }.ToJsonString();
        var executions = versions.Select(version => new StoredExecution
        {
            Id = Guid.CreateVersion7(now), WorkflowId = version.WorkflowId, Version = version.Number,
            EventSource = received.Source, EventId = received.Id, EventType = received.Type,
            State = ExecutionStateMachine.Initial.ToString(), CurrentNode = Parse(version.Document).StartNode,
            Context = context, CreatedAt = now, UpdatedAt = now
        }).ToList();
        db.AddRange(executions);
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        return new(true, executions.Select(e => e.Id).ToList());
    }

    public async Task<IReadOnlyList<Execution>> ClaimAsync(int maximum, CancellationToken cancellation)
    {
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation);
        var rows = await db.Set<StoredExecution>().FromSql($"""
            SELECT * FROM "Executions"
            WHERE "State" = 'Pending' OR ("State" = 'Waiting' AND "DueAt" <= {now}) OR ("State" = 'Running' AND "LeaseUntil" <= {now})
            ORDER BY COALESCE("DueAt", "CreatedAt") LIMIT {maximum} FOR UPDATE SKIP LOCKED
            """).ToListAsync(cancellation);
        var claimed = new List<Execution>();
        foreach (var row in rows)
        {
            row.Lease = Guid.NewGuid();
            row.LeaseUntil = now + LeaseDuration;
            var execution = new Execution(row.Id, row.WorkflowId, row.Version, Enum.Parse<ExecutionState>(row.State),
                row.CurrentNode, row.Attempt, row.DueAt, JsonNode.Parse(row.Context)!.AsObject(), row.Lease, row.Dispatched);
            if (execution.State != ExecutionState.Running)
                Record(row.Id, ExecutionStateMachine.Transition(execution, ExecutionState.Running, now));
            row.State = execution.State.ToString();
            row.UpdatedAt = now;
            claimed.Add(execution);
        }
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        return claimed;
    }

    public async Task<CompiledDag> LoadDocumentAsync(Guid workflowId, int version, CancellationToken cancellation) =>
        Parse(await db.Set<StoredVersion>().Where(v => v.WorkflowId == workflowId && v.Number == version)
            .Select(v => v.Document).SingleAsync(cancellation));

    public async Task<bool> SaveProgressAsync(Execution execution, Progress progress, CancellationToken cancellation)
    {
        var now = clock.GetUtcNow();
        var state = execution.State.ToString();
        var context = execution.Context.ToJsonString();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation);
        var updated = await db.Set<StoredExecution>().Where(e => e.Id == execution.Id && e.Lease == execution.Lease)
            .ExecuteUpdateAsync(row => row.SetProperty(e => e.State, state)
                .SetProperty(e => e.CurrentNode, execution.CurrentNode)
                .SetProperty(e => e.Attempt, execution.Attempt)
                .SetProperty(e => e.DueAt, execution.DueAt)
                .SetProperty(e => e.Dispatched, execution.Dispatched)
                .SetProperty(e => e.Context, context)
                .SetProperty(e => e.LeaseUntil, now + LeaseDuration)
                .SetProperty(e => e.UpdatedAt, now), cancellation);
        if (updated == 0) return false;
        if (progress.Step is { } step)
            db.Add(new StoredStep
            {
                ExecutionId = execution.Id, Node = step.Node, Attempt = step.Attempt, StartedAt = step.StartedAt,
                FinishedAt = step.FinishedAt, Result = step.Result, Input = Clean(step.Input)!,
                Detail = Clean(step.Detail), Error = Clean(step.Error)
            });
        if (progress.Change is { } change) Record(execution.Id, change);
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        db.ChangeTracker.Clear();
        return true;
    }

    public async Task<IReadOnlyList<ExecutionSummary>> ListAsync(Guid? workflowId, ExecutionState? state, CancellationToken cancellation)
    {
        var name = state?.ToString();
        var rows = await db.Set<StoredExecution>().AsNoTracking()
            .Where(e => (workflowId == null || e.WorkflowId == workflowId) && (name == null || e.State == name))
            .OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id).Take(100).ToListAsync(cancellation);
        return rows.Select(View).ToArray();
    }

    public async Task<ExecutionHistory?> FindAsync(Guid id, string userId, CancellationToken cancellation)
    {
        var row = await db.Set<StoredExecution>().AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, cancellation);
        if (row == null) return null;
        var steps = await db.Set<StoredStep>().Where(s => s.ExecutionId == id).OrderBy(s => s.Id)
            .Select(s => new Step(s.Node, s.Attempt, s.StartedAt, s.FinishedAt, s.Result, s.Input, s.Detail, s.Error)).ToListAsync(cancellation);
        var changes = await db.Set<StoredChange>().Where(c => c.ExecutionId == id).OrderBy(c => c.Id)
            .Select(c => new RecordedChange(c.Source, c.Target, c.Timestamp)).ToListAsync(cancellation);
        var document = await LoadDocumentAsync(row.WorkflowId, row.Version, cancellation);
        var owned = await db.Set<StoredWorkflow>().AnyAsync(w => w.Id == row.WorkflowId && w.OwnerId == userId, cancellation);
        var artifacts = await db.Set<StoredArtifact>().Where(a => a.ExecutionId == id).OrderBy(a => a.CreatedAt)
            .Select(a => new Artifact(a.Id, a.Node, a.FileName, a.MediaType, a.Size, a.Sha256, owned)).ToListAsync(cancellation);
        return new(View(row), steps, changes, document.Nodes.ToDictionary(n => n.Id, n => n.Type), artifacts);
    }

    private static ExecutionSummary View(StoredExecution row) => new(row.Id, row.WorkflowId, row.Version, row.EventId,
        row.EventType, row.State, row.CurrentNode, row.DueAt, row.CreatedAt, row.UpdatedAt);

    private static CompiledDag Parse(string document) => JsonSerializer.Deserialize<CompiledDag>(document, Json)!;

    // PostgreSQL text cannot hold the null character.
    private static string? Clean(string? text) => text?.Replace("\0", "");

    private void Record(Guid id, StateChange change) => db.Add(new StoredChange
    {
        ExecutionId = id, Source = change.Source.ToString(), Target = change.Target.ToString(), Timestamp = change.Timestamp
    });
}
