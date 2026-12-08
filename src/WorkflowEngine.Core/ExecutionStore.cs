using System.Text.Json.Nodes;

namespace WorkflowEngine.Core;

public sealed record IncomingEvent(string Source, string Id, string Type, JsonObject Data);

/// <summary>Executions started by an event. Accepted is false when the event had already arrived (CA-11a).</summary>
public sealed record EventReceipt(bool Accepted, IReadOnlyList<Guid> Executions);

public sealed record ExecutionSummary(Guid Id, Guid WorkflowId, int Version, string EventId, string EventType,
    string State, string CurrentNode, DateTimeOffset? DueAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record RecordedChange(string Source, string Target, DateTimeOffset Timestamp);

public sealed record ExecutionHistory(ExecutionSummary Execution, IReadOnlyList<Step> Steps, IReadOnlyList<RecordedChange> Changes,
    IReadOnlyDictionary<string, string> NodeTypes);

public interface IExecutionStore
{
    Task<EventReceipt> RegisterEventAsync(IncomingEvent received, CancellationToken cancellation);

    /// <summary>Takes pending, due and abandoned executions so that no other processor runs them (CA-13c).</summary>
    Task<IReadOnlyList<Execution>> ClaimAsync(int maximum, CancellationToken cancellation);

    Task<CompiledDag> LoadDocumentAsync(Guid workflowId, int version, CancellationToken cancellation);

    /// <summary>Commits one advance and renews the lease. Returns false when another processor took the execution.</summary>
    Task<bool> SaveProgressAsync(Execution execution, Progress progress, CancellationToken cancellation);

    Task<IReadOnlyList<ExecutionSummary>> ListAsync(Guid? workflowId, ExecutionState? state, CancellationToken cancellation);
    Task<ExecutionHistory?> FindAsync(Guid id, CancellationToken cancellation);
}
