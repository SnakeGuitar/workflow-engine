using System.Collections.Immutable;
using System.Text.Json;

namespace WorkflowEngine.Core;

public sealed record Position(double X, double Y);
public sealed record DiagramNode(string Id, string Type, JsonElement Parameters,
    Position? Position = null, string? Operation = null, string? ConnectionId = null);
public sealed record Edge(string Source, string Target, string? Output = null);
public sealed record WorkflowDiagram(DiagramNode[] Nodes, Edge[] Edges, string? Name = null);

/// <param name="Provider">Service whose connection the operation needs, or null.</param>
/// <param name="Outputs">Names under <c>nodes.&lt;id&gt;.response</c>, when they are known in advance.</param>
public sealed record Operation(string Name, string Version, string AdapterDigest, ImmutableArray<string> RequiredInputs,
    string? Provider = null, ImmutableArray<string> Outputs = default);

public sealed class OperationCatalog(IEnumerable<Operation> operations)
{
    private readonly ImmutableDictionary<string, Operation> entries =
        operations.ToImmutableDictionary(op => op.Name, StringComparer.Ordinal);

    public IEnumerable<Operation> All => entries.Values.OrderBy(op => op.Name, StringComparer.Ordinal);

    public OperationCatalog With(IEnumerable<Operation> more) => new(entries.Values.Concat(more));

    public Operation? Find(string name) => entries.GetValueOrDefault(name);

    public static OperationCatalog BuiltIn { get; } = new([
        new("Send email", "1", "", ["recipient", "subject", "body"]),
        new("Send SMS", "1", "", ["phone", "text"]),
        new("Call webhook", "1", "", ["url"]),
        new("local.document", "1", "", ["format", "title", "content"], null, ["artifactId", "fileName", "size", "sha256"]),
        new("local.analyze", "1", "", ["data", "groupBy", "value"], null, ["report", "artifactId", "fileName", "size", "sha256"]),
        new("Check zone", "1", "", ["latitude", "longitude", "zones"], null, ["zone", "inside", "nearest", "distanceMeters", "mapUrl"]),
        new("Create order", "1", "", ["customer", "items", "address"], null, ["orderId", "status", "etaMinutes"]),
        ServiceOperations.OpenAiSummarize.ToOperation()
    ]);
}
