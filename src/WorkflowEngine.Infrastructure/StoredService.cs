namespace WorkflowEngine.Infrastructure;

internal sealed class StoredConnection
{
    public Guid Id { get; set; }
    public required string OwnerId { get; set; }
    public required string Provider { get; set; }
    public required string Name { get; set; }
    public required string BaseUrl { get; set; }
    public string? HeaderName { get; set; }

    /// <summary>Encrypted with Data Protection. Deleted when the connection is revoked.</summary>
    public string? ProtectedCredential { get; set; }
    public bool Revoked { get; set; }
}

/// <summary>Immutable version of an operation that an Editor described (RF-101).</summary>
internal sealed class StoredOperation
{
    public required string OwnerId { get; set; }
    public required string Name { get; set; }
    public int Number { get; set; }
    public required string Descriptor { get; set; }
}

internal sealed class StoredArtifact
{
    public Guid Id { get; set; }
    public Guid ExecutionId { get; set; }
    public required string Node { get; set; }
    public required string FileName { get; set; }
    public required string MediaType { get; set; }
    public long Size { get; set; }
    public required string Sha256 { get; set; }
    public required byte[] Content { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
