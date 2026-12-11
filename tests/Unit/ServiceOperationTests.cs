using System.Text.Json;
using System.Text.Json.Nodes;
using WorkflowEngine.Core;
using WorkflowEngine.Infrastructure;
using Xunit;

namespace WorkflowEngine.Tests.Unit;

public class ServiceOperationTests
{
    [Fact]
    public void AnalysisCountsAveragesAndFindsTheLongestRun()
    {
        var report = AnalyzeAction.Analyze("group,value\nA,2\nB,4\nA,6\nC,3\nC,2", "group", "value");
        Assert.Equal("A: count 2, mean 4\nB: count 1, mean 4\nC: count 2, mean 2.5\nLongest increasing run: 2, 4, 6 (length 3)", report);
        Assert.Throws<FormatException>(() => AnalyzeAction.Analyze("group,value\nA,x", "group", "value"));
        Assert.Throws<FormatException>(() => AnalyzeAction.Analyze("group,value\nA,1", "other", "value"));
    }

    /// <summary>A mark without its process means a crash around the call (CA-100e).</summary>
    [Fact]
    public async Task InterruptedCallIsNotRepeated()
    {
        var node = new CompiledNode("call", "Action", JsonSerializer.SerializeToElement(new { }), "crm.save", "1", "", "connection");
        var dag = new CompiledDag([node], [], "call", ["call"]);
        var action = new CountingAction();
        var interpreter = new ExecutionInterpreter([action], TimeProvider.System);
        Execution Create(bool dispatched) =>
            new(Guid.NewGuid(), Guid.NewGuid(), 1, ExecutionState.Running, "call", 1, null, new JsonObject(), Guid.Empty, dispatched);

        var normal = Create(false);
        Assert.Null((await interpreter.ExecuteStepAsync(normal, dag, default)).Step);
        Assert.True(normal.Dispatched);
        Assert.Equal(0, action.Calls);
        await interpreter.ExecuteStepAsync(normal, dag, default);
        Assert.Equal((1, ExecutionState.Completed), (action.Calls, normal.State));

        var recovered = Create(true);
        Assert.Equal("delivery_uncertain", (await interpreter.ExecuteStepAsync(recovered, dag, default)).Step!.Error);
        Assert.Equal((1, ExecutionState.Failed), (action.Calls, recovered.State));
    }

    private sealed class CountingAction : IAction
    {
        public int Calls { get; private set; }
        public string Name => ExecutionInterpreter.ConnectedOperation;
        public bool StoresResponse => true;
        public bool SendsAtMostOnce => true;
        public string Summarize(JsonObject parameters) => "";

        public Task<ActionResult> ExecuteAsync(JsonObject parameters, ActionCall call, CancellationToken cancellation)
        {
            Calls++;
            return Task.FromResult(new ActionResult(ActionOutcome.Success, 200));
        }
    }
}
