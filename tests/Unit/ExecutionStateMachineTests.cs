using System.Text.Json.Nodes;
using WorkflowEngine.Core;
using Xunit;

namespace WorkflowEngine.Tests.Unit;

public class ExecutionStateMachineTests
{
    private static readonly string[] Allowed =
        ["Pending>Running", "Running>Waiting", "Running>Completed", "Running>Failed", "Waiting>Running"];

    public static IEnumerable<object[]> Pairs() => from source in Enum.GetValues<ExecutionState>()
                                                   from target in Enum.GetValues<ExecutionState>()
                                                   select new object[] { source, target };

    [Theory, MemberData(nameof(Pairs))]
    public void OnlyTheSpecifiedTransitionsAreAccepted(ExecutionState source, ExecutionState target)
    {
        var execution = new Execution(Guid.NewGuid(), Guid.NewGuid(), 1, source, "a", 1, null, new JsonObject(), Guid.Empty);
        if (Allowed.Contains($"{source}>{target}"))
        {
            Assert.Equal(new(source, target, DateTimeOffset.UnixEpoch),
                ExecutionStateMachine.Transition(execution, target, DateTimeOffset.UnixEpoch));
            Assert.Equal(target, execution.State);
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => ExecutionStateMachine.Transition(execution, target, DateTimeOffset.UnixEpoch));
            Assert.Equal(source, execution.State);
        }
    }
}
