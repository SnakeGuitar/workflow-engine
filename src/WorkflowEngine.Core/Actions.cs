using System.Text.Json.Nodes;

namespace WorkflowEngine.Core;

public enum ActionOutcome { Success, Retryable, PermanentFailure }

public sealed record ActionResult(ActionOutcome Outcome, int? StatusCode = null, JsonNode? Response = null, string? Error = null);

public interface IAction
{
    string Name { get; }

    /// <summary>Whether later nodes can read the result from <c>nodes.&lt;id&gt;</c> (CA-16g).</summary>
    bool StoresResponse { get; }

    /// <summary>Short text for the history. Must leave out headers and query strings, which can hold credentials.</summary>
    string Summarize(JsonObject parameters);

    /// <param name="reference">Same value on every attempt, so the receiver can discard duplicates (RN-06).</param>
    Task<ActionResult> ExecuteAsync(JsonObject parameters, string reference, CancellationToken cancellation);
}
