using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using WorkflowEngine.Core;
using WorkflowEngine.Infrastructure;

namespace WorkflowEngine.Api;

internal static class ServiceEndpoints
{
    internal static void MapServices(this WebApplication app)
    {
        var connections = app.MapGroup("/api/connections").RequireAuthorization("Edit");
        connections.MapGet("/", (ClaimsPrincipal user, ServiceRegistry registry, CancellationToken ct) => registry.ListAsync(user.Id(), ct));
        connections.MapPost("/", async (NewConnection request, ClaimsPrincipal user, ServiceRegistry registry, CancellationToken ct) =>
        {
            var (created, error) = await registry.ConnectAsync(user.Id(), request, ct);
            return created == null ? Results.BadRequest(new { error }) : Results.Ok(created);
        });
        connections.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal user, ServiceRegistry registry, CancellationToken ct) =>
            await registry.RevokeAsync(user.Id(), id, ct) ? Results.NoContent() : Results.NotFound());

        app.MapGet("/api/operations", async (ClaimsPrincipal user, ServiceRegistry registry, CancellationToken ct) =>
            (await registry.CatalogAsync(user.Id(), ct)).All.Select(operation => new
            {
                operation.Name, operation.Version, operation.Provider, Inputs = operation.RequiredInputs,
                Outputs = operation.Outputs.IsDefault ? [] : operation.Outputs
            })).RequireAuthorization("Read");
        app.MapPost("/api/operations", async (HttpOperation operation, ClaimsPrincipal user, ServiceRegistry registry, CancellationToken ct) =>
        {
            if (ServiceOperations.Check(operation) is { } error) return Results.BadRequest(new { error });
            try { return Results.Ok(await registry.PublishAsync(user.Id(), operation, ct)); }
            catch (DbUpdateException) { return Results.Conflict(new { error = "Another version was saved at the same time. Try again." }); }
        }).RequireAuthorization("Edit");

        app.MapGet("/api/artifacts/{id:guid}", async (Guid id, ClaimsPrincipal user, ArtifactStore artifacts, CancellationToken ct) =>
            await artifacts.ReadAsync(id, user.Id(), ct) is { } file
                ? Results.File(file.Content, file.MediaType, file.FileName) : Results.NotFound()).RequireAuthorization("Read");

        // Shopify signs the exact bytes of the body, so it is read before parsing.
        app.MapPost("/api/hooks/{connectionId:guid}", async (Guid connectionId, HttpContext context, ServiceRegistry registry, IExecutionStore store) =>
        {
            using var body = new MemoryStream();
            await context.Request.Body.CopyToAsync(body, context.RequestAborted);
            var headers = context.Request.Headers;
            var received = await ShopifyOrders.VerifyAsync(registry, connectionId, body.ToArray(),
                headers["X-Shopify-Hmac-Sha256"].FirstOrDefault(), headers["X-Shopify-Topic"].FirstOrDefault(), context.RequestAborted);
            if (received == null) return Results.Unauthorized();
            await store.RegisterEventAsync(received, context.RequestAborted);
            return Results.Ok();
        }).AllowAnonymous();
    }
}
