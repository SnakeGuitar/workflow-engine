using System.Text.Json.Nodes;

namespace WorkflowEngine.Core;

public enum ExecutionState { Pending, Running, Waiting, Completed, Failed }

public sealed record StateChange(ExecutionState Source, ExecutionState Target, DateTimeOffset Timestamp);

/// <summary>One recorded attempt at a node (RN-12).</summary>
public sealed record Step(string Node, int Attempt, DateTimeOffset StartedAt, DateTimeOffset FinishedAt,
    string Result, string Input, string? Detail = null, string? Error = null);

/// <summary>What one advance commits in a single transaction. A timer that starts waiting has no step yet.</summary>
public sealed record Progress(Step? Step, StateChange? Change);

public sealed class Execution(Guid id, Guid workflowId, int version, ExecutionState state, string currentNode,
    int attempt, DateTimeOffset? dueAt, JsonObject context, Guid lease, bool dispatched = false)
{
    public Guid Id => id;
    public Guid WorkflowId => workflowId;
    public int Version => version;
    public Guid Lease => lease;
    public JsonObject Context => context;
    public ExecutionState State { get; internal set; } = state;
    public string CurrentNode { get; internal set; } = currentNode;
    public int Attempt { get; internal set; } = attempt;

    /// <summary>Saved before a call that must not be repeated (CA-100e).</summary>
    public bool Dispatched { get; internal set; } = dispatched;

    /// <summary>True only in the process that saved the mark. After a crash nobody knows whether the call was made.</summary>
    internal bool DispatchedHere { get; set; }

    /// <summary>Set while the current node waits, and kept after the wait ends until the node finishes.</summary>
    public DateTimeOffset? DueAt { get; internal set; } = dueAt;
}

/// <summary>The only component that changes the state of an execution (requirements 5.1, AR-18).</summary>
public static class ExecutionStateMachine
{
    public static ExecutionState Initial => ExecutionState.Pending;

    public static bool Allows(ExecutionState source, ExecutionState target) => (source, target) is
        (ExecutionState.Pending, ExecutionState.Running)
        or (ExecutionState.Running, ExecutionState.Waiting or ExecutionState.Completed or ExecutionState.Failed)
        or (ExecutionState.Waiting, ExecutionState.Running);

    public static StateChange Transition(Execution execution, ExecutionState target, DateTimeOffset timestamp)
    {
        var source = execution.State;
        if (!Allows(source, target)) throw new InvalidOperationException($"An execution cannot change from {source} to {target}.");
        execution.State = target;
        return new(source, target, timestamp);
    }
}
