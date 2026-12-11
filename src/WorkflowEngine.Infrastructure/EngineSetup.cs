using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WorkflowEngine.Core;

namespace WorkflowEngine.Infrastructure;

public static class EngineSetup
{
    private static readonly Guid SampleId = new("a0000000-0000-4000-8000-000000000001");

    /// <summary>Examples installed once on an empty slot: the assignment (RF-19), a reported incident (RF-103) and a purchase (RF-104).</summary>
    private static readonly (Guid Id, string Resource)[] Samples =
    [
        (SampleId, "activation-reminder.json"),
        (new("a0000000-0000-4000-8000-000000000002"), "incident-alert.json"),
        (new("a0000000-0000-4000-8000-000000000003"), "purchase-order.json")
    ];

    public static void AddEngine(this IServiceCollection services, IConfiguration configuration)
    {
        var simulator = SimulatorUrl(configuration);
        services.AddSingleton(_ => new ThirdPartyClient(
            OutgoingNetwork.CreateClient(simulator, configuration.GetValue<bool>("Webhooks:BlockPrivateNetworks")), simulator));
        services.AddSingleton<IAction, SendEmailAction>();
        services.AddSingleton<IAction, SendSmsAction>();
        services.AddSingleton<IAction, CallWebhookAction>();
        services.AddSingleton<IAction, ConnectedOperationAction>();
        services.AddSingleton<IAction, DocumentAction>();
        services.AddSingleton<IAction, AnalyzeAction>();
        services.AddSingleton<IAction, CheckZoneAction>();
        services.AddSingleton<IAction, CreateOrderAction>();
        services.AddSingleton<ArtifactStore>();
        services.AddSingleton(_ => new ProviderClient(OutgoingNetwork.CreateClient(simulator,
            configuration.GetValue<bool>("Webhooks:BlockPrivateNetworks"), reuseConnections: false)));
        services.AddScoped<ServiceRegistry>();
        var protection = services.AddDataProtection().SetApplicationName("WorkflowEngine");
        if (configuration["DataProtection:KeysPath"] is { Length: > 0 } keys) protection.PersistKeysToFileSystem(new DirectoryInfo(keys));
        services.AddSingleton<ExecutionInterpreter>();
        services.AddScoped<IExecutionStore, PostgresExecutionStore>();
        services.AddHostedService<ExecutionWorker>();
    }

    public static Uri SimulatorUrl(IConfiguration configuration) =>
        new((configuration["Simulator:BaseUrl"] ?? "http://localhost:5090").TrimEnd('/') + "/");

    /// <summary>The assignment example (RF-19), calling the configured simulator.</summary>
    public static WorkflowDiagram ReadSample(IConfiguration configuration) => ReadSample(configuration, "activation-reminder.json");

    private static WorkflowDiagram ReadSample(IConfiguration configuration, string resource)
    {
        using var stream = typeof(EngineSetup).Assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd().Replace("http://simulator.invalid/", SimulatorUrl(configuration).ToString());
        return JsonSerializer.Deserialize<WorkflowDiagram>(text, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    /// <summary>Installs each example once. Later changes made by an Editor are kept.</summary>
    public static async Task InstallSampleAsync(IServiceProvider services, IConfiguration configuration)
    {
        foreach (var (id, resource) in Samples) await InstallAsync(services, configuration, id, resource);
    }

    private static async Task InstallAsync(IServiceProvider services, IConfiguration configuration, Guid id, string resource)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkflowDatabase>();
        var owner = await db.Users.Where(user => user.Role == "Editor").OrderBy(user => user.UserName).FirstOrDefaultAsync();
        if (owner == null || await db.Set<StoredWorkflow>().AnyAsync(workflow => workflow.Id == id)) return;
        db.Add(new StoredWorkflow
        {
            Id = id, OwnerId = owner.Id,
            Diagram = JsonSerializer.Serialize(ReadSample(configuration, resource), new JsonSerializerOptions(JsonSerializerDefaults.Web))
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var change = await scope.ServiceProvider.GetRequiredService<IWorkflowStore>()
            .ChangeAsync(id, owner.Id, null, WorkflowCommand.Activate, CancellationToken.None);
        if (change.Errors.Count > 0) throw new InvalidOperationException($"Sample workflow {resource}: " + string.Join("; ", change.Errors));
    }
}
