namespace WorkflowEngine.Core;

public sealed record SavedWorkflow(Guid Id, string OwnerId, string State, int Version, WorkflowDiagram Diagram);
public sealed record WorkflowChange(SavedWorkflow? Workflow, IReadOnlyList<string> Errors, bool Forbidden = false);

public interface IWorkflowStore
{
    Task<IReadOnlyList<SavedWorkflow>> ListAsync(CancellationToken cancellation);
    Task<SavedWorkflow?> FindAsync(Guid id, CancellationToken cancellation);
    Task<WorkflowChange> CreateAsync(string ownerId, WorkflowDiagram diagram, CancellationToken cancellation);
    Task<WorkflowChange> ChangeAsync(Guid id, string userId, WorkflowDiagram? replacement, WorkflowCommand command,
        CancellationToken cancellation);

    /// <summary>Returns null when the workflow does not exist.</summary>
    Task<IReadOnlyList<string>?> ValidateAsync(Guid id, CancellationToken cancellation);
}

public enum WorkflowCommand { Save, Activate, Deactivate }
