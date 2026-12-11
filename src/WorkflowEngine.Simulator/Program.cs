using System.Text.Json;
using System.Text.Json.Nodes;

namespace WorkflowEngine.Simulator;

public class Program
{
    private static readonly string[] Services = ["email", "sms", "http", "orders"];

    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<Inbox>();
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 1024 * 1024);
        var app = builder.Build();
        app.UseDefaultFiles();
        app.UseStaticFiles();
        MapReceivers(app);
        MapAdministration(app);
        app.Run();
    }

    private static void MapReceivers(WebApplication app)
    {
        app.MapPost("/email", (HttpContext context, Inbox inbox) => ReceiveAsync(context, inbox, "email", "recipient"));
        app.MapPost("/sms", (HttpContext context, Inbox inbox) => ReceiveAsync(context, inbox, "sms", "phone"));
        app.MapPost("/http/{**path}", (HttpContext context, Inbox inbox) => ReceiveAsync(context, inbox, "http", null));
        app.MapPost("/orders", (HttpContext context, Inbox inbox) => ReceiveAsync(context, inbox, "orders", "customer"));
    }

    private static async Task<IResult> ReceiveAsync(HttpContext context, Inbox inbox, string service, string? destinationField)
    {
        var text = await new StreamReader(context.Request.Body).ReadToEndAsync(context.RequestAborted);
        JsonNode? content;
        try { content = JsonNode.Parse(text); }
        catch (JsonException) { content = JsonValue.Create(text); }
        var path = "/" + context.Request.RouteValues["path"];
        var destination = destinationField == null ? path : (content as JsonObject)?[destinationField]?.ToString() ?? "";

        var failure = inbox.TakeFailure(service);
        if (failure?.Kind == "error") return Results.Json(new { error = "Simulated error" }, statusCode: failure.Status);
        if (failure?.Kind == "network")
        {
            context.Abort();
            return Results.Empty;
        }
        if (failure?.Kind == "latency") await Task.Delay(TimeSpan.FromSeconds(failure.Seconds), context.RequestAborted);
        var message = inbox.Receive(service, destination, content, context.Request.Headers["X-Reference"].FirstOrDefault());
        if (failure?.Kind == "late") await Task.Delay(TimeSpan.FromSeconds(failure.Seconds), context.RequestAborted);

        // A repeated order gets the number it was given the first time (RF-104).
        if (service == "orders") return Results.Ok(OrderAnswer(message));
        if (service != "http") return Results.Ok(new { accepted = true });
        var answer = inbox.FindAnswer(path);
        return Results.Json(answer.Body, statusCode: answer.Status);
    }

    private static JsonObject OrderAnswer(Message message) =>
        new() { ["orderId"] = Inbox.OrderId(message.Id), ["status"] = "accepted", ["etaMinutes"] = 40 };

    private static void MapAdministration(WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/messages", (string? service, Inbox inbox) => inbox.List(service));
        api.MapDelete("/messages", (Inbox inbox) =>
        {
            inbox.Clear();
            return Results.NoContent();
        });
        api.MapGet("/answers", (Inbox inbox) => inbox.Answers());
        api.MapPut("/answers", (Answer answer, Inbox inbox) =>
        {
            if (answer.Path?.StartsWith('/') != true || answer.Status is < 200 or > 599)
                return Results.BadRequest(new { error = "Use a path that starts with / and a status from 200 to 599." });
            inbox.SetAnswer(answer);
            return Results.NoContent();
        });
        api.MapGet("/failures", (Inbox inbox) => inbox.Failures());
        api.MapPut("/failures/{service}", (string service, Failure failure, Inbox inbox) =>
        {
            if (!Services.Contains(service) || failure.Kind is not ("error" or "latency" or "network" or "late")
                || failure.Status is < 400 or > 599 || failure.Seconds is not (>= 0 and <= 120) || failure.Remaining is < 1)
                return Results.BadRequest(new { error = "Use a status from 400 to 599, up to 120 seconds and at least one request." });
            inbox.SetFailure(service, failure);
            return Results.NoContent();
        });
        api.MapDelete("/failures/{service}", (string service, Inbox inbox) =>
        {
            inbox.SetFailure(service, null);
            return Results.NoContent();
        });
    }
}
