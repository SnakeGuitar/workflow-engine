using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WorkflowEngine.Core;

namespace WorkflowEngine.Infrastructure;

/// <summary>Claims executions every second and runs each one until it waits or ends (ADR-03).</summary>
public sealed class ExecutionWorker(IServiceScopeFactory scopes, ExecutionInterpreter interpreter,
    IConfiguration configuration, ILogger<ExecutionWorker> logger) : BackgroundService
{
    private const int Capacity = 16;

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        if (configuration.GetConnectionString("WorkflowDatabase") == null) return;
        var running = new HashSet<Task>();
        while (!stopping.IsCancellationRequested)
        {
            running.RemoveWhere(task => task.IsCompleted);
            var claimed = 0;
            try
            {
                if (running.Count < Capacity)
                {
                    using var scope = scopes.CreateScope();
                    var store = scope.ServiceProvider.GetRequiredService<IExecutionStore>();
                    var executions = await store.ClaimAsync(Capacity - running.Count, stopping);
                    claimed = executions.Count;
                    foreach (var execution in executions) running.Add(RunAsync(execution, stopping));
                }
            }
            catch (Exception error) when (!stopping.IsCancellationRequested)
            {
                logger.LogError(error, "Executions could not be claimed. Trying again.");
            }
            catch (OperationCanceledException) { break; }

            // With work in progress, continue as soon as a place is free. Otherwise check again in one second.
            var pause = Task.Delay(TimeSpan.FromSeconds(1), stopping);
            await (claimed > 0 && running.Count > 0 ? Task.WhenAny(running.Append(pause)) : Task.WhenAny(pause));
        }
        await Task.WhenAll(running);
    }

    private async Task RunAsync(Execution execution, CancellationToken stopping)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<IExecutionStore>();
            var document = await store.LoadDocumentAsync(execution.WorkflowId, execution.Version, stopping);
            while (execution.State == ExecutionState.Running)
            {
                var progress = await interpreter.ExecuteStepAsync(execution, document, stopping);
                if (!await store.SaveProgressAsync(execution, progress, stopping)) return;
            }
        }
        catch (Exception error)
        {
            // The lease expires and the same step runs again with the same reference.
            if (!stopping.IsCancellationRequested) logger.LogError(error, "Execution {ExecutionId} was interrupted.", execution.Id);
        }
    }
}
