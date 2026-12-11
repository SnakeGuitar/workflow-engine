namespace WorkflowEngine.Infrastructure;

internal sealed class StoredEvent
{
    public required string Source { get; set; }
    public required string Id { get; set; }
    public required string Type { get; set; }
    public required string Data { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
}

internal sealed class StoredExecution
{
    public Guid Id { get; set; }
    public Guid WorkflowId { get; set; }
    public int Version { get; set; }
    public required string EventSource { get; set; }
    public required string EventId { get; set; }
    public required string EventType { get; set; }
    public required string State { get; set; }
    public required string CurrentNode { get; set; }
    public int Attempt { get; set; } = 1;
    public DateTimeOffset? DueAt { get; set; }
    public bool Dispatched { get; set; }
    public Guid Lease { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    // Plain text: jsonb rejects some valid JSON that events and webhook responses can contain.
    public required string Context { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Append-only history (RN-12).</summary>
internal sealed class StoredStep
{
    public long Id { get; set; }
    public Guid ExecutionId { get; set; }
    public required string Node { get; set; }
    public int Attempt { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset FinishedAt { get; set; }
    public required string Result { get; set; }
    public required string Input { get; set; }
    public string? Detail { get; set; }
    public string? Error { get; set; }
}

/// <summary>Append-only state changes (RN-30).</summary>
internal sealed class StoredChange
{
    public long Id { get; set; }
    public Guid ExecutionId { get; set; }
    public required string Source { get; set; }
    public required string Target { get; set; }
    public DateTimeOffset Timestamp { get; set; }
}
