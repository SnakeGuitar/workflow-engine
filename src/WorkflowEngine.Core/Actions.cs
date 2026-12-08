using System.Text.Json.Nodes;

namespace WorkflowEngine.Core;

public enum ActionOutcome { Success, Retryable, PermanentFailure }

public sealed record ActionResult(ActionOutcome Outcome, int? StatusCode = null, JsonNode? Response = null, string? Error = null);

public sealed record ActionCall(Guid ExecutionId, Guid WorkflowId, CompiledNode Node)
{
    /// <summary>Same value on every attempt, so the receiver can discard duplicates (RN-06).</summary>
    public string Reference => $"{ExecutionId}:{Node.Id}";
}

public interface IAction
{
    string Name { get; }

    /// <summary>Whether later nodes can read the result from <c>nodes.&lt;id&gt;</c> (CA-16g).</summary>
    bool StoresResponse { get; }

    /// <summary>Short text for the history. Must leave out headers and query strings, which can hold credentials.</summary>
    string Summarize(JsonObject parameters);

    /// <summary>The receiver cannot discard duplicates, so a lost answer ends the execution (CA-100e).</summary>
    bool SendsAtMostOnce => false;

    Task<ActionResult> ExecuteAsync(JsonObject parameters, ActionCall call, CancellationToken cancellation);
}
