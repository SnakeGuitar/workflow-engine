using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WorkflowEngine.Core;

namespace WorkflowEngine.Infrastructure;

/// <summary>Sends one POST and classifies the answer (RN-29).</summary>
public sealed class ThirdPartyClient(HttpClient http, Uri simulator)
{
    public const string ReferenceHeader = "X-Reference";
    private const int MaximumResponse = 256 * 1024;

    public Task<ActionResult> SendToSimulatorAsync(string path, JsonObject message, string reference, CancellationToken cancellation) =>
        SendAsync(new Uri(simulator, path), message.ToJsonString(), [], reference, cancellation);

    public async Task<ActionResult> SendAsync(Uri url, string body, IReadOnlyList<KeyValuePair<string, string>> headers,
        string reference, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json"))
        };
        foreach (var (name, value) in headers)
        {
            if (value.Any(char.IsControl)) return Failure($"Header {name} has an invalid value.");
            if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                if (!MediaTypeHeaderValue.TryParse(value, out var type)) return Failure("Header Content-Type has an invalid value.");
                request.Content.Headers.ContentType = type;
            }
            else if (!request.Headers.TryAddWithoutValidation(name, value)) return Failure($"Header {name} is not allowed.");
        }
        request.Headers.Remove(ReferenceHeader);
        request.Headers.Add(ReferenceHeader, reference);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var status = (int)response.StatusCode;
            if (status >= 500) return new(ActionOutcome.Retryable, status, Error: $"The service answered {status}.");
            if (status >= 300) return Failure($"The service answered {status}.", status);
            return new(ActionOutcome.Success, status, await ReadAsync(response.Content, timeout.Token));
        }
        catch (PrivateNetworkException error) { return Failure(error.Message); }
        catch (HttpRequestException error) when (error.InnerException is PrivateNetworkException inner) { return Failure(inner.Message); }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return new(ActionOutcome.Retryable, Error: "The service did not answer in 10 seconds.");
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            return new(ActionOutcome.Retryable, Error: "The service could not be reached.");
        }
    }

    private static ActionResult Failure(string error, int? status = null) => new(ActionOutcome.PermanentFailure, status, Error: error);

    /// <summary>JSON is stored as data and anything else as text. Responses over the limit are not stored.</summary>
    private static async Task<JsonNode?> ReadAsync(HttpContent content, CancellationToken cancellation)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellation);
        var buffer = new byte[MaximumResponse + 1];
        var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellation);
        if (length is 0 or > MaximumResponse) return null;
        var text = Encoding.UTF8.GetString(buffer, 0, length);
        try { return JsonNode.Parse(text); }
        catch (JsonException) { return JsonValue.Create(text); }
    }
}

internal static class Parameter
{
    internal static string Text(this JsonObject parameters, string name) =>
        parameters[name] is { } value ? ContextValues.Text(value) : "";
}

public sealed class SendEmailAction(ThirdPartyClient client) : IAction
{
    public string Name => "Send email";
    public bool StoresResponse => false;
    public string Summarize(JsonObject parameters) => $"To {parameters.Text("recipient")}: {parameters.Text("subject")}";

    public Task<ActionResult> ExecuteAsync(JsonObject parameters, ActionCall call, CancellationToken cancellation) =>
        client.SendToSimulatorAsync("email", new()
        {
            ["recipient"] = parameters.Text("recipient"), ["subject"] = parameters.Text("subject"), ["body"] = parameters.Text("body")
        }, call.Reference, cancellation);
}

public sealed class SendSmsAction(ThirdPartyClient client) : IAction
{
    public string Name => "Send SMS";
    public bool StoresResponse => false;
    public string Summarize(JsonObject parameters) => $"To {parameters.Text("phone")}: {parameters.Text("text")}";

    public Task<ActionResult> ExecuteAsync(JsonObject parameters, ActionCall call, CancellationToken cancellation) =>
        client.SendToSimulatorAsync("sms", new() { ["phone"] = parameters.Text("phone"), ["text"] = parameters.Text("text") },
            call.Reference, cancellation);
}

public sealed class CallWebhookAction(ThirdPartyClient client) : IAction
{
    public string Name => "Call webhook";
    public bool StoresResponse => true;

    public string Summarize(JsonObject parameters) =>
        Uri.TryCreate(parameters.Text("url"), UriKind.Absolute, out var url)
            ? $"POST {url.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped)}" : "POST";

    public Task<ActionResult> ExecuteAsync(JsonObject parameters, ActionCall call, CancellationToken cancellation)
    {
        if (!Uri.TryCreate(parameters.Text("url"), UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
            return Task.FromResult(new ActionResult(ActionOutcome.PermanentFailure, Error: "The webhook URL is not valid."));
        var headers = parameters["headers"] is JsonObject list
            ? list.Select(h => KeyValuePair.Create(h.Key, h.Value == null ? "" : ContextValues.Text(h.Value))).ToArray() : [];
        return client.SendAsync(url, parameters.Text("body"), headers, call.Reference, cancellation);
    }
}
