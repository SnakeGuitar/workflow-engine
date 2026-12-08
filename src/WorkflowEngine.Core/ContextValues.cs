using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WorkflowEngine.Core;

public sealed class MissingVariableException(string path) : Exception($"Variable {path} has no value.");

/// <summary>Reads the execution context for conditions (RN-40) and fills variables in parameters (RN-41).</summary>
public static partial class ContextValues
{
    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [GeneratedRegex(@"\{([A-Za-z_][\w-]*(?:\.[\w-]+)+)\}")]
    private static partial Regex Variable();

    public static IEnumerable<string> Variables(string template) => Variable().Matches(template).Select(match => match.Groups[1].Value);

    /// <summary>Returns null when the data does not exist or is a JSON null.</summary>
    public static JsonNode? Find(JsonNode context, string path)
    {
        JsonNode? current = context;
        foreach (var name in path.Trim().Split('.'))
            current = current switch
            {
                JsonObject item => item.TryGetPropertyValue(name, out var value) ? value : null,
                JsonArray list => int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                    && index < list.Count ? list[index] : null,
                _ => null
            };
        return current;
    }

    public static string Text(JsonNode value) => value.GetValueKind() == JsonValueKind.String
        ? value.GetValue<string>() : value.ToJsonString(Readable);

    /// <summary>Fills the variables of every parameter. Values keep the syntax of URLs and JSON bodies intact.</summary>
    public static JsonObject Resolve(JsonObject parameters, JsonNode context)
    {
        var result = new JsonObject();
        foreach (var (name, value) in parameters)
        {
            if (name == "url" && value?.GetValueKind() == JsonValueKind.String)
                result[name] = Fill(value.GetValue<string>(), context, Uri.EscapeDataString);
            else if (name == "body" && value?.GetValueKind() == JsonValueKind.String && ParseStructure(value.GetValue<string>()) is { } body)
                result[name] = Resolve(body, context)!.ToJsonString(Readable);
            else result[name] = Resolve(value, context);
        }
        return result;
    }

    private static JsonNode? Resolve(JsonNode? value, JsonNode context) => value switch
    {
        JsonObject item => new JsonObject(item.Select(p => KeyValuePair.Create(p.Key, Resolve(p.Value, context)))),
        JsonArray list => new JsonArray(list.Select(entry => Resolve(entry, context)).ToArray()),
        not null when value.GetValueKind() == JsonValueKind.String => Fill(value.GetValue<string>(), context, text => text),
        _ => value?.DeepClone()
    };

    private static string Fill(string template, JsonNode context, Func<string, string> escape) =>
        Variable().Replace(template, match =>
        {
            var path = match.Groups[1].Value;
            return escape(Text(Find(context, path) ?? throw new MissingVariableException(path)));
        });

    private static JsonNode? ParseStructure(string text)
    {
        try { return JsonNode.Parse(text) is JsonObject or JsonArray ? JsonNode.Parse(text) : null; }
        catch (JsonException) { return null; }
    }

    public static bool Matches(JsonNode actual, string comparison, JsonNode? expected)
    {
        if (comparison == "exists") return true;
        if (expected == null) return false;
        return comparison switch
        {
            "=" => Same(actual, expected),
            "≠" => !Same(actual, expected),
            "contains" => actual is JsonArray list ? list.Any(entry => entry != null && Same(entry, expected))
                : actual.GetValueKind() == JsonValueKind.String && Text(actual).Contains(Text(expected), StringComparison.Ordinal),
            _ => Compare(actual, expected) is { } order && comparison switch
            {
                ">" => order > 0,
                "≥" => order >= 0,
                "<" => order < 0,
                "≤" => order <= 0,
                _ => false
            }
        };
    }

    // Numbers sent as text, such as "5", compare as numbers.
    private static bool Same(JsonNode left, JsonNode right) =>
        Number(left) is { } first && Number(right) is { } second ? first == second : Text(left) == Text(right);

    private static int? Compare(JsonNode left, JsonNode right)
    {
        if (Number(left) is { } first && Number(right) is { } second) return first.CompareTo(second);
        return left.GetValueKind() == JsonValueKind.String && right.GetValueKind() == JsonValueKind.String
            ? string.CompareOrdinal(Text(left), Text(right)) : null;
    }

    private static decimal? Number(JsonNode value) =>
        value.GetValueKind() is JsonValueKind.Number or JsonValueKind.String
        && decimal.TryParse(Text(value), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out var number) ? number : null;
}
