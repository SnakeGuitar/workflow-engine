using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WorkflowEngine.Core;

namespace WorkflowEngine.Infrastructure;

public sealed record ProviderClient(HttpClient Http);

/// <summary>Runs an HTTP operation with the owner's connection. It never repeats a call that may have arrived (CA-100e).</summary>
public sealed class ConnectedOperationAction(IServiceScopeFactory scopes, ProviderClient client) : IAction
{
    private const int MaximumResponse = 1024 * 1024;

    public string Name => ExecutionInterpreter.ConnectedOperation;
    public bool StoresResponse => true;
    public bool SendsAtMostOnce => true;
    public string Summarize(JsonObject parameters) => "";

    public async Task<ActionResult> ExecuteAsync(JsonObject parameters, ActionCall call, CancellationToken cancellation)
    {
        using var scope = scopes.CreateScope();
        var registry = scope.ServiceProvider.GetRequiredService<ServiceRegistry>();
        var db = scope.ServiceProvider.GetRequiredService<WorkflowDatabase>();
        var owner = await db.Set<StoredWorkflow>().Where(w => w.Id == call.WorkflowId).Select(w => w.OwnerId).SingleAsync(cancellation);
        var connection = await registry.OpenAsync(call.Node.ConnectionId, cancellation);
        if (connection == null || connection.OwnerId != owner) return Failure("The connection was revoked or does not exist.");
        var operation = await registry.FindOperationAsync(owner, call.Node, cancellation);
        if (operation == null || operation.Provider != connection.Provider) return Failure("This version of the operation is not available.");

        var template = new JsonObject { ["url"] = operation.Path, ["body"] = operation.Body ?? "" };
        var resolved = ContextValues.Resolve(template, new JsonObject { ["input"] = parameters.DeepClone() });
        var path = resolved.Text("url");
        if (path.Split('/', '?').Any(part => part is "." or "..")) return Failure("An input is not valid in the address.");
        using var request = new HttpRequestMessage(new(operation.Method), new Uri(connection.BaseUrl, path));
        if (!string.IsNullOrEmpty(operation.Body))
            request.Content = new StringContent(resolved.Text("body"), Encoding.UTF8, new MediaTypeHeaderValue("application/json"));
        request.Headers.TryAddWithoutValidation("User-Agent", "WorkflowEngine");
        request.Headers.TryAddWithoutValidation(ThirdPartyClient.ReferenceHeader, call.Reference);
        if (connection.HeaderName != null && !request.Headers.TryAddWithoutValidation(connection.HeaderName, connection.Credential))
            return Failure("The header of the connection is not allowed.");
        return await SendAsync(request, operation, connection.Credential, cancellation);
    }

    private async Task<ActionResult> SendAsync(HttpRequestMessage request, HttpOperation operation, string? key, CancellationToken cancellation)
    {
        // Shorter than the execution lease.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            using var response = await client.Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var status = (int)response.StatusCode;
            if (status >= 300) return Failure($"The service answered {status}.", status);
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            var buffer = new byte[MaximumResponse + 1];
            var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, timeout.Token);
            if (length > MaximumResponse) return Failure("The answer is too large.", status);
            return Map(operation, status, Encoding.UTF8.GetString(buffer, 0, length), key);
        }
        catch (PrivateNetworkException error) { return Failure(error.Message); }
        catch (HttpRequestException error) when (error.InnerException is PrivateNetworkException inner) { return Failure(inner.Message); }
        catch (HttpRequestException error) when (error.HttpRequestError is HttpRequestError.NameResolutionError
            or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError)
        {
            return new(ActionOutcome.Retryable, Error: "The service could not be reached.");
        }
        catch (Exception error) when (!cancellation.IsCancellationRequested
            && error is HttpRequestException or IOException or OperationCanceledException)
        {
            return Failure("delivery_uncertain");
        }
    }

    /// <summary>Stores only the declared outputs.</summary>
    private static ActionResult Map(HttpOperation operation, int status, string text, string? key)
    {
        JsonNode? answer = null;
        try
        {
            if (operation.Outputs.Count > 0 && text.Length > 0) answer = JsonNode.Parse(text);
        }
        catch (JsonException) { return Failure("The service did not answer with JSON.", status); }
        var outputs = new JsonObject();
        foreach (var (name, path) in operation.Outputs)
        {
            var value = answer == null ? null : ContextValues.Find(answer, path);
            if (value == null) return Failure($"The answer has no value for {name}.", status);
            if (key != null && ContextValues.Text(value).Contains(key.Split(' ')[^1], StringComparison.Ordinal))
                return Failure($"The answer repeats the key in {name}.", status);
            outputs[name] = value.DeepClone();
        }
        return new(ActionOutcome.Success, status, outputs);
    }

    private static ActionResult Failure(string error, int? status = null) => new(ActionOutcome.PermanentFailure, status, Error: error);
}
