using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Transforms;

namespace SamplePortal.Api;

/// <summary>
/// Serves the Angular app and forwards /platform/{service}/api/* to the shared services, so the browser talks to one
/// address and no separate web server is needed. The shared services check the user's token themselves.
/// </summary>
public static class WebHosting
{
    public static void AddWebHosting(this WebApplicationBuilder builder)
    {
        var services = builder.Configuration.GetSection("Platform:Services").GetChildren().ToList();
        builder.Services.AddReverseProxy().LoadFromMemory(
            [.. services.Select(s => new RouteConfig
            {
                RouteId = s.Key, ClusterId = s.Key, AuthorizationPolicy = "anonymous",
                Match = new RouteMatch { Path = $"/platform/{s.Key.ToLowerInvariant()}/api/{{**rest}}" },
            }.WithTransformPathRemovePrefix($"/platform/{s.Key.ToLowerInvariant()}"))],
            [.. services.Select(s => new ClusterConfig
            {
                ClusterId = s.Key,
                Destinations = new Dictionary<string, DestinationConfig> { ["main"] = new() { Address = s.Value! } },
            })]);
    }

    public static void UseWebHosting(this WebApplication app)
    {
        var authority = app.Configuration["Web:Authority"] is { Length: > 0 } a ? new Uri(a).GetLeftPart(UriPartial.Authority) : "";
        var csp = $"default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; " +
                  $"connect-src 'self' {authority}; frame-src 'self' {authority}; frame-ancestors 'self'; base-uri 'self'; object-src 'none'";
        app.Use((ctx, next) =>
        {
            ctx.Response.Headers.ContentSecurityPolicy = csp;
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            ctx.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            return next(ctx);
        });
        if (!app.Environment.IsDevelopment()) app.UseHsts();
        app.UseDefaultFiles();
        app.UseStaticFiles();
    }

    public static void MapWebHosting(this WebApplication app)
    {
        app.MapReverseProxy();
        // Read by the Angular app at start-up, so one build runs in every environment. Holds no secrets.
        app.MapGet("/config.json", (IConfiguration c) => new
        {
            authMode = c["Auth:Mode"] == "Dev" ? "dev" : "entra",
            clientId = c["Web:ClientId"],
            authority = c["Web:Authority"],
            portalScope = c["Web:PortalScope"],
            platformScope = c["Web:PlatformScope"],
            layout = c["Web:Layout"] ?? "top",
            languages = c.GetSection("Web:Languages").Get<string[]>() ?? ["en", "ar"],
        }).AllowAnonymous();
        app.Map("/api/{**_}", () => Results.NotFound());
        app.Map("/platform/{**_}", () => Results.NotFound());
        app.MapFallbackToFile("index.html").AllowAnonymous();
    }
}
