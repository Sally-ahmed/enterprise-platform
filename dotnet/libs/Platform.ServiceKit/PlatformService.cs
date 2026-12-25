using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Platform.Clients;

namespace Platform.ServiceKit;

/// <summary>Throw from anywhere in a request to return a clean error with a stable code the UI can translate.</summary>
public class AppException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public static AppException NotFound() => new(404, "not_found", "The item was not found.");
    public static AppException Invalid(string code, string message) => new(400, code, message);
    public static AppException Conflict(string code, string message) => new(409, code, message);
}

public static class PlatformServiceExtensions
{
    /// <summary>
    /// Everything a service or portal API needs. Also call builder.Services.AddValidation() in Program.cs: the compiler only
    /// generates input checks in the project that calls it. Set sendsMessages when it uses the outbox or the platform clients.
    /// </summary>
    public static WebApplicationBuilder AddPlatformService<TDb>(this WebApplicationBuilder builder, bool sendsMessages = false)
        where TDb : PlatformDbContext
    {
        builder.AddPlatformHost();
        builder.AddPlatformDatabase<TDb>();
        var checks = builder.Services.AddHealthChecks().AddCheck<DbHealthCheck<TDb>>("database", tags: ["ready"], timeout: TimeSpan.FromSeconds(5));
        if (sendsMessages)
        {
            builder.Services.AddPlatformClients(builder.Configuration);
            builder.Services.AddHostedService<OutboxWorker<TDb>>();
            checks.AddCheck<OutboxHealthCheck<TDb>>("outbox", timeout: TimeSpan.FromSeconds(5));
        }
        return builder;
    }

    /// <summary>The same without a database: settings file, sign-in, errors, health and tracing.</summary>
    public static WebApplicationBuilder AddPlatformHost(this WebApplicationBuilder builder)
    {
        // One settings file per service, kept outside the program folder so upgrades never overwrite it.
        if (Environment.GetEnvironmentVariable("PLATFORM_CONFIG") is { Length: > 0 } settings)
            builder.Configuration.AddJsonFile(Path.GetFullPath(settings), optional: false, reloadOnChange: false);
        // Each call does nothing unless the process was started by that service manager, so one build runs anywhere.
        builder.Services.AddWindowsService();
        builder.Services.AddSystemd();
        builder.AddPlatformSecurity();

        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = c =>
        {
            if (c.Exception is AppException e)
            {
                c.ProblemDetails.Status = c.HttpContext.Response.StatusCode = e.Status;
                c.ProblemDetails.Title = e.Message;
                c.ProblemDetails.Type = null;
                c.ProblemDetails.Extensions["code"] = e.Code;
            }
        });
        builder.Services.AddOpenApi();
        builder.Services.AddHealthChecks();
        builder.Services.Configure<ForwardedHeadersOptions>(o =>
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);

        if (!builder.Environment.IsDevelopment()) builder.Logging.AddJsonConsole();
        if (builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"] is not null)
            builder.Services.AddOpenTelemetry()
                .WithTracing(t => t.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation())
                .WithMetrics(m => m.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation())
                .UseOtlpExporter();

        return builder;
    }

    public static WebApplication UsePlatformService(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            // Refusals such as "wrong file type" are normal answers, not faults to log.
            SuppressDiagnosticsCallback = c => c.Exception is AppException,
            StatusCodeSelector = e => e switch
            {
                AppException a => a.Status,
                BadHttpRequestException b => b.StatusCode,
                DbUpdateConcurrencyException => 409,
                _ => 500,
            },
        });
        app.UseStatusCodePages();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
        app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") }).AllowAnonymous();
        app.MapActuator();
        if (app.Environment.IsDevelopment()) app.MapOpenApi().AllowAnonymous();
        return app;
    }

    /// <summary>
    /// Runs the service. "--schema-script file" writes the CREATE script for the configured database and exits, for DBA review.
    /// Tables are only created automatically in Development.
    /// </summary>
    public static async Task RunPlatformServiceAsync<TDb>(this WebApplication app, string[] args) where TDb : PlatformDbContext
    {
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TDb>();
            var schema = Array.IndexOf(args, "--schema-script");
            if (schema >= 0)
            {
                // SQL*Plus only accepts the block terminator on a line of its own.
                await File.WriteAllTextAsync(args[schema + 1], Regex.Replace(db.Database.GenerateCreateScript(), @"(?<=\S)/(?=\r?$)", "\n/", RegexOptions.Multiline, TimeSpan.FromSeconds(5)));
                return;
            }
            if (app.Environment.IsDevelopment() && app.Configuration.GetValue("Database:AutoCreate", false))
                await db.Database.EnsureCreatedAsync();
        }
        await app.RunAsync();
    }
}

internal class DbHealthCheck<TDb>(TDb db) : IHealthCheck where TDb : DbContext
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await db.Database.CanConnectAsync(cancellationToken) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Cannot connect to the database.");
}
