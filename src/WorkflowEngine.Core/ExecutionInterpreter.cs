using System.Text.Json;
using System.Text.Json.Nodes;

namespace WorkflowEngine.Core;

/// <summary>Runs the current node of an execution, using only the compiled document (ADR-16, AR-17).</summary>
public sealed class ExecutionInterpreter(IEnumerable<IAction> actions, TimeProvider clock)
{
    /// <summary>Name of the action that runs every operation bound to a connection.</summary>
    public const string ConnectedOperation = "Connected operation";

    /// <summary>Waits before attempts 2, 3 and 4 (RN-09).</summary>
    private static readonly TimeSpan[] RetryDelays =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30)];

    private readonly Dictionary<string, IAction> registry = actions.ToDictionary(action => action.Name, StringComparer.Ordinal);

    public async Task<Progress> ExecuteStepAsync(Execution execution, CompiledDag dag, CancellationToken cancellation)
    {
        var node = dag.Nodes.Single(n => n.Id == execution.CurrentNode);
        var started = clock.GetUtcNow();
        switch (node.Type)
        {
            case "Event":
                return Advance(execution, dag, null, Success(execution, started, Text(node, "eventType"), "Event received"));
            case "Timer":
                var duration = TimeSpan.FromSeconds(node.Parameters.GetProperty("durationSeconds").GetDouble());
                if (execution.DueAt is not { } due)
                    return new(null, Wait(execution, started + duration, started));
                return Advance(execution, dag, null, Success(execution, due - duration, $"Wait {duration:c}", "Wait finished"));
            case "Condition":
                return Decide(execution, dag, node, started);
            default:
                return await ActAsync(execution, dag, node, started, cancellation);
        }
    }

    private Progress Decide(Execution execution, CompiledDag dag, CompiledNode node, DateTimeOffset started)
    {
        var path = Text(node, "path");
        var comparison = Text(node, "operator");
        var expected = node.Parameters.TryGetProperty("value", out var value) ? JsonNode.Parse(value.GetRawText()) : null;
        var actual = ContextValues.Find(execution.Context, path);
        var output = actual != null && ContextValues.Matches(actual, comparison, expected) ? "yes" : "no";
        var detail = actual == null ? $"{path} does not exist, followed \"{output}\""
            : $"Value is {Shorten(ContextValues.Text(actual))}, followed \"{output}\"";
        var input = comparison == "exists" || expected == null ? $"{path} {comparison}"
            : $"{path} {comparison} {Shorten(ContextValues.Text(expected))}";
        return Advance(execution, dag, output, Success(execution, started, input, detail));
    }

    private async Task<Progress> ActAsync(Execution execution, CompiledDag dag, CompiledNode node,
        DateTimeOffset started, CancellationToken cancellation)
    {
        var input = node.Operation ?? "";
        IAction? action = null;
        if (execution.Dispatched && !execution.DispatchedHere)
            return Fail(execution, new(node.Id, execution.Attempt, started, started, "Error", input, Error: "delivery_uncertain"));
        ActionResult result;
        try
        {
            action = registry.GetValueOrDefault(node.ConnectionId == null ? input : ConnectedOperation) ?? throw new InvalidOperationException($"Action {input} is not available.");
            var parameters = ContextValues.Resolve(JsonObject.Create(node.Parameters)!, execution.Context);
            if (action.SendsAtMostOnce && !execution.Dispatched)
            {
                execution.Dispatched = execution.DispatchedHere = true;
                return new(null, null);
            }
            if (node.ConnectionId == null) input = Shorten(action.Summarize(parameters));
            result = await action.ExecuteAsync(parameters, new(execution.Id, execution.WorkflowId, node), cancellation);
        }
        catch (Exception error) when (!cancellation.IsCancellationRequested)
        {
            result = new(ActionOutcome.PermanentFailure, Error: error is MissingVariableException or InvalidOperationException
                ? error.Message : $"Unexpected error: {error.GetType().Name}");
        }

        if (result.Outcome == ActionOutcome.Success)
        {
            if (action!.StoresResponse)
            {
                if (execution.Context["nodes"] is not JsonObject nodes) execution.Context["nodes"] = nodes = [];
                nodes[node.Id] = new JsonObject { ["statusCode"] = result.StatusCode, ["response"] = result.Response?.DeepClone() };
            }
            return Advance(execution, dag, null, Success(execution, started, input,
                result.StatusCode == null ? "Done" : $"Answered {result.StatusCode}"));
        }

        var now = clock.GetUtcNow();
        var step = new Step(node.Id, execution.Attempt, started, now, "Error", input, Error: result.Error);
        if (result.Outcome == ActionOutcome.Retryable && execution.Attempt <= RetryDelays.Length)
        {
            var due = now + RetryDelays[execution.Attempt - 1];
            execution.Attempt++;
            execution.Dispatched = execution.DispatchedHere = false;
            return new(step, Wait(execution, due, now));
        }
        return Fail(execution, step);
    }

    private static Progress Fail(Execution execution, Step step) =>
        new(step, ExecutionStateMachine.Transition(execution, ExecutionState.Failed, step.FinishedAt));

    private Step Success(Execution execution, DateTimeOffset started, string input, string detail) =>
        new(execution.CurrentNode, execution.Attempt, started, clock.GetUtcNow(), "Success", input, detail);

    private static StateChange Wait(Execution execution, DateTimeOffset due, DateTimeOffset now)
    {
        execution.DueAt = due;
        return ExecutionStateMachine.Transition(execution, ExecutionState.Waiting, now);
    }

    private static Progress Advance(Execution execution, CompiledDag dag, string? output, Step step)
    {
        execution.DueAt = null;
        execution.Dispatched = execution.DispatchedHere = false;
        var edge = dag.Edges.FirstOrDefault(e => e.Source == execution.CurrentNode && (output == null || e.Output == output));
        if (edge == null)
            return new(step, ExecutionStateMachine.Transition(execution, ExecutionState.Completed, step.FinishedAt));
        execution.CurrentNode = edge.Target;
        execution.Attempt = 1;
        return new(step, null);
    }

    private static string Text(CompiledNode node, string name) =>
        node.Parameters.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    private static string Shorten(string text) => text.Length <= 200 ? text : text[..200] + "…";
}
