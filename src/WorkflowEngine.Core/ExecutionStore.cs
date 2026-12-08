using System.Text.Json.Nodes;

namespace WorkflowEngine.Core;

/// <param name="Tester">Editor who sends a test event. It starts no workflow connected to another person's accounts.</param>
public sealed record IncomingEvent(string Source, string Id, string Type, JsonObject Data, string? Tester = null)
{
    /// <summary>The installation key is one source and each trigger connection is another (RN-39).</summary>
    public const string Integration = "integration";
}

/// <summary>A file produced by an execution. CanDownload is true only for the workflow owner.</summary>
public sealed record Artifact(Guid Id, string Node, string FileName, string MediaType, long Size, string Sha256, bool CanDownload);

/// <summary>Executions started by an event. Accepted is false when the event had already arrived (CA-11a).</summary>
public sealed record EventReceipt(bool Accepted, IReadOnlyList<Guid> Executions);

public sealed record ExecutionSummary(Guid Id, Guid WorkflowId, int Version, string EventId, string EventType,
    string State, string CurrentNode, DateTimeOffset? DueAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record RecordedChange(string Source, string Target, DateTimeOffset Timestamp);

public sealed record ExecutionHistory(ExecutionSummary Execution, IReadOnlyList<Step> Steps, IReadOnlyList<RecordedChange> Changes,
    IReadOnlyDictionary<string, string> NodeTypes, IReadOnlyList<Artifact> Artifacts);

public interface IExecutionStore
{
    Task<EventReceipt> RegisterEventAsync(IncomingEvent received, CancellationToken cancellation);

    /// <summary>Takes pending, due and abandoned executions so that no other processor runs them (CA-13c).</summary>
    Task<IReadOnlyList<Execution>> ClaimAsync(int maximum, CancellationToken cancellation);

    Task<CompiledDag> LoadDocumentAsync(Guid workflowId, int version, CancellationToken cancellation);

    /// <summary>Commits one advance and renews the lease. Returns false when another processor took the execution.</summary>
    Task<bool> SaveProgressAsync(Execution execution, Progress progress, CancellationToken cancellation);

    Task<IReadOnlyList<ExecutionSummary>> ListAsync(Guid? workflowId, ExecutionState? state, CancellationToken cancellation);
    Task<ExecutionHistory?> FindAsync(Guid id, string userId, CancellationToken cancellation);
}
