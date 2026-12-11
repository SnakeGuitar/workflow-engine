using System.Text.Json;

namespace WorkflowEngine.Core;

public sealed class WorkflowValidator(OperationCatalog catalog)
{
    public static bool Supports(string type) => type is "Event" or "Condition" or "Timer" or "Action";

    public IReadOnlyList<string> Validate(WorkflowDiagram diagram)
    {
        var errors = new List<string>();
        var nodes = new Dictionary<string, DiagramNode>(StringComparer.Ordinal);
        foreach (var node in diagram.Nodes)
        {
            if (string.IsNullOrWhiteSpace(node.Id)) errors.Add("missing node identifier");
            else if (!nodes.TryAdd(node.Id, node)) errors.Add($"{node.Id}: duplicate identifier");
            ValidateNode(node, errors);
        }
        foreach (var node in nodes.Values) ValidateOutputs(node, nodes, errors);
        var starts = nodes.Values.Where(n => n.Type == "Event").ToArray();
        if (starts.Length == 0) errors.Add("missing start event");
        if (starts.Length > 1) errors.Add("multiple start events");
        var outgoing = nodes.Keys.ToDictionary(id => id, _ => new List<Edge>());
        foreach (var edge in diagram.Edges)
        {
            if (edge.Source == null || edge.Target == null || !nodes.ContainsKey(edge.Source) || !nodes.ContainsKey(edge.Target))
            {
                errors.Add($"unknown endpoint on edge {edge.Source} to {edge.Target}");
                continue;
            }
            outgoing[edge.Source].Add(edge);
        }
        foreach (var node in nodes.Values)
        {
            var edges = outgoing[node.Id];
            if (node.Type == "Condition")
            {
                if (edges.Any(e => e.Output is not ("yes" or "no")) || edges.GroupBy(e => e.Output).Any(g => g.Count() > 1))
                    errors.Add($"{node.Id}: expected at most one yes and one no output");
            }
            else if (edges.Count > 1) errors.Add($"{node.Id}: expected at most one output");
        }
        var reached = new HashSet<string>();
        var pending = new Stack<string>(starts.Select(n => n.Id));
        while (pending.TryPop(out var id))
            if (reached.Add(id))
                foreach (var edge in outgoing[id]) pending.Push(edge.Target);
        foreach (var id in nodes.Keys.Except(reached)) errors.Add($"{id}: unreachable node");
        DetectCycles(outgoing, errors);
        return errors;
    }

    /// <summary>References to an operation with declared outputs must name one of them (CA-100c).</summary>
    private void ValidateOutputs(DiagramNode node, Dictionary<string, DiagramNode> nodes, List<string> errors)
    {
        if (node.Parameters.ValueKind != JsonValueKind.Object) return;
        IEnumerable<string> paths = Texts(node.Parameters).SelectMany(ContextValues.Variables);
        if (node.Type == "Condition")
            paths = node.Parameters.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.String ? [path.GetString()!] : [];
        foreach (var reference in paths.Distinct())
        {
            var parts = reference.Trim().Split('.');
            if (parts.Length < 2 || parts[0] != "nodes" || !nodes.TryGetValue(parts[1], out var source)
                || catalog.Find(source.Operation ?? "") is not { Outputs.IsDefault: false } operation) continue;
            if (parts is not [_, _, "statusCode"] && (parts.Length < 4 || parts[2] != "response" || !operation.Outputs.Contains(parts[3])))
                errors.Add($"{node.Id}: unknown output {reference}");
        }
    }

    private static IEnumerable<string> Texts(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => [value.GetString()!],
        JsonValueKind.Object => value.EnumerateObject().SelectMany(property => Texts(property.Value)),
        JsonValueKind.Array => value.EnumerateArray().SelectMany(Texts),
        _ => []
    };

    private static void DetectCycles(Dictionary<string, List<Edge>> outgoing, List<string> errors)
    {
        var finished = new HashSet<string>();
        var path = new List<string>();
        var active = new Dictionary<string, int>();
        var frames = new Stack<(string Id, int Next)>();
        foreach (var root in outgoing.Keys)
        {
            if (finished.Contains(root)) continue;
            frames.Push((root, 0));
            while (frames.TryPop(out var frame))
            {
                var (id, next) = frame;
                if (next == 0)
                {
                    active.Add(id, path.Count);
                    path.Add(id);
                }
                if (next == outgoing[id].Count)
                {
                    path.RemoveAt(path.Count - 1);
                    active.Remove(id);
                    finished.Add(id);
                    continue;
                }
                frames.Push((id, next + 1));
                var target = outgoing[id][next].Target;
                if (active.TryGetValue(target, out var index))
                    errors.Add("cycle: " + string.Join(" -> ", path.Skip(index).Append(target)));
                else if (!finished.Contains(target)) frames.Push((target, 0));
            }
        }
    }

    private void ValidateNode(DiagramNode node, List<string> errors)
    {
        var parameters = node.Parameters;
        string? Field(string name) =>
            parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        void Require(string name)
        {
            if (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty(name, out var value)
                || value.ValueKind == JsonValueKind.Null || (value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString())))
                errors.Add($"{node.Id}: missing {name}");
        }

        switch (node.Type)
        {
            case "Event":
                Require("eventType");
                break;
            case "Timer":
                if (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("durationSeconds", out var duration)
                    || duration.ValueKind != JsonValueKind.Number || !duration.TryGetDouble(out var seconds)
                    || seconds <= 0 || seconds > TimeSpan.FromDays(90).TotalSeconds)
                    errors.Add($"{node.Id}: timer must be positive and at most 90 days");
                break;
            case "Condition":
                Require("path");
                if (Field("operator") is not ("=" or "≠" or ">" or "≥" or "<" or "≤" or "contains" or "exists"))
                    errors.Add($"{node.Id}: unknown condition operator");
                if (Field("operator") != "exists") Require("value");
                break;
            case "Action":
                var operation = catalog.Find(node.Operation ?? "");
                if (operation == null) errors.Add($"{node.Id}: unknown action {node.Operation}");
                else
                {
                    foreach (var input in operation.RequiredInputs) Require(input);
                    if (operation.Provider != null && node.ConnectionId == null) errors.Add($"{node.Id}: choose a connection");
                    if (operation.Provider == null && node.ConnectionId != null) errors.Add($"{node.Id}: this action does not use a connection");
                }
                if (node.Operation == "local.document" && Field("format") is not (null or "" or "docx" or "pptx" or "xlsx"))
                    errors.Add($"{node.Id}: use docx, pptx or xlsx");
                if (node.Operation == "Check zone") ValidateZone(node.Id, Field, errors);
                if (node.Operation == "Call webhook" && (!Uri.TryCreate(Field("url"), UriKind.Absolute, out var uri)
                    || uri.Scheme is not ("http" or "https") || string.IsNullOrEmpty(uri.Host)))
                    errors.Add($"{node.Id}: invalid webhook URL");
                break;
            default:
                errors.Add($"{node.Id}: unsupported node type {node.Type}");
                break;
        }
    }

    /// <summary>Written coordinates must be on the map and zones must parse; variables are checked when the step runs (RF-103).</summary>
    private static void ValidateZone(string id, Func<string, string?> field, List<string> errors)
    {
        foreach (var (name, limit) in new[] { ("latitude", 90.0), ("longitude", 180.0) })
            if (field(name) is { Length: > 0 } text && !text.Contains('{') && !GeoZones.TryCoordinate(text, limit, out _))
                errors.Add($"{id}: {name} must be a number from -{limit} to {limit}");
        if (field("zones") is { Length: > 0 } zones && !zones.Contains('{'))
        {
            try { GeoZones.Parse(zones); }
            catch (FormatException error) { errors.Add($"{id}: {error.Message}"); }
        }
    }
}
