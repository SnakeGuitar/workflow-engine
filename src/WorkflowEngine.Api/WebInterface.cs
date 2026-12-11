using WorkflowEngine.Infrastructure;
using Yarp.ReverseProxy.Transforms;

namespace WorkflowEngine.Api;

internal static class WebInterface
{
    /// <summary>Serves the compiled SPA from the same origin as the API (ADR-08).</summary>
    internal static void UseWebInterface(this WebApplication app)
    {
        app.Use((context, next) =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "same-origin";
            headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; "
                + "font-src 'self' data:; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
            return next();
        });
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = file => file.Context.Response.Headers.CacheControl =
                file.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache"
        });
    }

    /// <summary>
    /// The simulator has no sign-in (RF-30), so it is not published to the internet.
    /// Editors reach it through this address, with their session.
    /// </summary>
    internal static void MapSimulator(this WebApplication app)
    {
        app.MapForwarder("/simulator/{**path}", EngineSetup.SimulatorUrl(app.Configuration).ToString(), transforms =>
        {
            transforms.AddPathRemovePrefix("/simulator");
            transforms.AddRequestHeaderRemove("Cookie");
        }).RequireAuthorization("Edit");
    }
}
