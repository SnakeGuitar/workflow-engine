using WorkflowEngine.Core;
using WorkflowEngine.Infrastructure;

namespace WorkflowEngine.Api;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddAccounts(builder.Configuration);
        builder.Services.AddAccess();
        builder.Services.AddSingleton(OperationCatalog.BuiltIn);
        builder.Services.AddSingleton<WorkflowCompiler>();
        builder.Services.AddScoped<IWorkflowStore, PostgresWorkflowStore>();
        builder.Services.AddEngine(builder.Configuration);
        builder.Services.AddHttpForwarder();
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 1024 * 1024);
        var app = builder.Build();
        if (!app.Environment.IsEnvironment("Testing") || app.Configuration.GetConnectionString("WorkflowDatabase") != null)
        {
            await Accounts.InitializeAsync(app.Services, app.Configuration);
            await EngineSetup.InstallSampleAsync(app.Services, app.Configuration);
        }
        app.UseWebInterface();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapSession();
        app.MapWorkflows();
        app.MapEvents();
        app.MapExecutions();
        app.MapSimulator();
        await app.RunAsync();
    }
}
