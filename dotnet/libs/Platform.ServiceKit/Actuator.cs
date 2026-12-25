using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Platform.ServiceKit;

/// <summary>
/// /actuator/health and /actuator/info, in the shape Spring Boot Actuator uses, so one monitor reads .NET and Java services alike.
/// Anyone may see which parts are up; the reasons and /info need Platform.Service, Platform.Operator or Platform.Admin.
/// </summary>
public static class Actuator
{
    /// <summary>UsePlatformService does this for you. Any other .NET app can call it after AddHealthChecks().</summary>
    public static void MapActuator(this WebApplication app)
    {
        var group = app.MapGroup("/actuator").ExcludeFromDescription();
        group.MapGet("/health", async (HttpContext http, HealthCheckService checks, CancellationToken ct) =>
        {
            var report = await checks.CheckHealthAsync(ct);
            var details = MaySeeDetails(http);
            var body = new
            {
                status = Name(report.Status),
                components = report.Entries.ToDictionary(e => e.Key, e => Component(e.Value, details)),
            };
            http.Response.Headers.CacheControl = "no-store";
            return Results.Json(body, statusCode: report.Status == HealthStatus.Unhealthy ? 503 : 200);
        }).AllowAnonymous();

        group.MapGet("/info", (IHostEnvironment env) =>
        {
            using var process = Process.GetCurrentProcess();
            var started = process.StartTime.ToUniversalTime();
            return new
            {
                name = env.ApplicationName,
                version = Assembly.Load(new AssemblyName(env.ApplicationName)).GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
                environment = env.EnvironmentName,
                host = Environment.MachineName,
                runtime = RuntimeInformation.FrameworkDescription,
                startedAt = started,
                uptimeSeconds = (long)(DateTime.UtcNow - started).TotalSeconds,
                memoryMegabytes = process.WorkingSet64 / 1024 / 1024,
                cpuSeconds = (long)process.TotalProcessorTime.TotalSeconds,
                threads = process.Threads.Count,
            };
        }).RequireAuthorization(new AuthorizationPolicyBuilder().RequireAssertion(c => c.Resource is HttpContext http && MaySeeDetails(http)).Build());
    }

    private static bool MaySeeDetails(HttpContext http) =>
        http.User.HasClaim(c => c is { Type: "roles", Value: PlatformRoles.Service or PlatformRoles.Operator or PlatformRoles.Admin });

    private static Dictionary<string, object> Component(HealthReportEntry e, bool details)
    {
        var result = new Dictionary<string, object> { ["status"] = Name(e.Status) };
        if (!details) return result;
        var more = new Dictionary<string, object>(e.Data);
        if (e.Description is not null) more["description"] = e.Description;
        if (more.Count > 0) result["details"] = more;
        return result;
    }

    private static string Name(HealthStatus s) => s switch { HealthStatus.Healthy => "UP", HealthStatus.Degraded => "DEGRADED", _ => "DOWN" };
}

/// <summary>Degraded when messages to other services were given up on, or have waited too long.</summary>
internal class OutboxHealthCheck<TDb>(TDb db) : IHealthCheck where TDb : PlatformDbContext
{
    private const int TooLongMinutes = 15;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var before = DateTime.UtcNow.AddMinutes(-TooLongMinutes);
        int failed, delayed;
        try
        {
            failed = await db.Outbox.CountAsync(m => m.State == OutboxState.Dead, cancellationToken);
            delayed = await db.Outbox.CountAsync(m => m.State == OutboxState.Pending && m.CreatedAt < before, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException) { return HealthCheckResult.Unhealthy("The outbox cannot be read."); }
        var data = new Dictionary<string, object> { ["failed"] = failed, ["delayed"] = delayed };
        return failed + delayed == 0
            ? HealthCheckResult.Healthy(data: data)
            : HealthCheckResult.Degraded("Messages to other services are failing. See LAST_ERROR in OUTBOX_MESSAGE.", data: data);
    }
}
