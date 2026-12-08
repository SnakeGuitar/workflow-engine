using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WorkflowEngine.Core;

/// <summary>
/// An HTTP call described as data (RF-101). Path and Body use {input.name}. Outputs maps each output to a path in the JSON answer.
/// The connection supplies the host, so a descriptor can never send a credential somewhere else.
/// </summary>
public sealed record HttpOperation(string Name, string Version, string Provider, string Method, string Path,
    string? Body, ImmutableArray<string> Inputs, ImmutableDictionary<string, string> Outputs)
{
    public Operation ToOperation() => new(Name, Version, Digest(), Inputs, Provider, [.. Outputs.Keys.Order(StringComparer.Ordinal)]);

    public string Digest()
    {
        var content = JsonSerializer.SerializeToUtf8Bytes(new object?[] { Name, Version, Provider, Method, Path, Body, Inputs,
            Outputs.OrderBy(o => o.Key, StringComparer.Ordinal).Select(o => new[] { o.Key, o.Value }) });
        return Convert.ToHexStringLower(SHA256.HashData(content));
    }
}

public static partial class ServiceOperations
{
    public const string ShopifyOrder = "shopify.order.created";

    public static HttpOperation OpenAiSummarize { get; } = new("openai.summarize", "1", "openai", "POST", "/v1/chat/completions",
        """
        {"model": "{input.model}", "messages": [
          {"role": "system", "content": "{input.instructions}"}, {"role": "user", "content": "{input.items}"}]}
        """, ["items", "instructions", "model"],
        ImmutableDictionary<string, string>.Empty.Add("text", "choices.0.message.content"));

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_-]{0,49}\z")]
    private static partial Regex Simple();

    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,39}\.[A-Za-z][A-Za-z0-9_-]{0,49}\z")]
    private static partial Regex OperationName();

    public static bool ValidProvider(string? provider) =>
        provider != null && OperationName().IsMatch(provider + ".x") && !provider.Contains('.')
        && provider is not ("openai" or "shopify" or "local");

    /// <summary>Returns what is wrong with a descriptor written by an Editor, or null.</summary>
    public static string? Check(HttpOperation operation)
    {
        if (!ValidProvider(operation.Provider))
            return "Use a service ID with lowercase letters, numbers and -, different from the built-in ones.";
        if (!OperationName().IsMatch(operation.Name ?? "") || !operation.Name!.StartsWith(operation.Provider + ".", StringComparison.Ordinal))
            return "Use an operation name with letters, numbers, - and _.";
        if (operation.Method is not ("GET" or "POST" or "PUT" or "PATCH" or "DELETE")) return "Use GET, POST, PUT, PATCH or DELETE.";
        if (operation.Path?.StartsWith('/') != true || operation.Path.StartsWith("//", StringComparison.Ordinal)
            || operation.Path.Contains('\\') || operation.Path.Contains('#')) return "Use a path that starts with one /.";
        if (operation.Inputs.IsDefault || operation.Outputs == null || operation.Inputs.Length > 20 || operation.Outputs.Count > 20
            || operation.Inputs.Distinct().Count() != operation.Inputs.Length
            || !operation.Inputs.Concat(operation.Outputs.Keys).All(name => name != null && Simple().IsMatch(name)))
            return "Use up to 20 different inputs and outputs, named with letters, numbers, - and _.";
        if (operation.Outputs.Values.Any(string.IsNullOrWhiteSpace)) return "Write where each output is in the answer.";
        if (!string.IsNullOrEmpty(operation.Body) && !IsStructure(operation.Body))
            return "Write the body as a JSON object, with variables inside quotes.";
        var unknown = ContextValues.Variables(operation.Path + " " + operation.Body)
            .FirstOrDefault(path => !path.StartsWith("input.", StringComparison.Ordinal) || !operation.Inputs.Contains(path[6..]));
        return unknown == null ? null : $"{{{unknown}}} is not an input of this operation.";
    }

    private static bool IsStructure(string text)
    {
        try { return JsonNode.Parse(text) is JsonObject or JsonArray; }
        catch (JsonException) { return false; }
    }
}
