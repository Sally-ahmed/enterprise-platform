using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MonitorService;
using Platform.ServiceKit;
using SamplePortal.Api;
using static Platform.Tests.TestUsers;

namespace Platform.Tests;

public class BoardTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly CheckResult Up = new(ServiceStatus.Up, null, []);
    private static readonly CheckResult Down = new(ServiceStatus.Down, "HTTP 503", []);
    private static MonitorOptions Options => new() { FailuresBeforeAlert = 2, Services = [new() { Name = "A", Url = "http://a" }] };

    [Fact]
    public void One_bad_answer_is_ignored_two_alert_and_recovery_is_immediate()
    {
        var b = new Board(Options);
        Assert.False(b.Apply("A", Up, 1, T0).Alert);
        Assert.Null(b.Apply("A", Down, 1, T0.AddMinutes(1)).Change);
        Assert.Null(b.Apply("A", Up, 1, T0.AddMinutes(2)).Change);
        Assert.Null(b.Apply("A", Down, 1, T0.AddMinutes(3)).Change);
        var (change, alert) = b.Apply("A", Down, 1, T0.AddMinutes(4));
        Assert.True(alert);
        Assert.Equal(ServiceStatus.Down, change!.Status);
        Assert.False(b.Apply("A", Down, 1, T0.AddMinutes(5)).Alert);
        Assert.True(b.Apply("A", Up, 1, T0.AddMinutes(6)).Alert);
    }

    [Fact]
    public void Restart_does_not_repeat_an_alert_or_lose_the_start_time()
    {
        List<ServiceEvent> saved = [new(T0, "A", ServiceStatus.Down, "x"), new(T0.AddMinutes(5), "A", ServiceStatus.Unknown, null)];
        var b = new Board(Options, saved);
        b.Apply("A", Down, 1, T0.AddMinutes(10));
        var (change, alert) = b.Apply("A", Down, 1, T0.AddMinutes(11));
        Assert.NotNull(change);
        Assert.False(alert);
        Assert.Equal(T0, b.View(T0.AddMinutes(12)).Services[0].Since);
        Assert.True(b.Apply("A", Up, 1, T0.AddMinutes(13)).Alert);
    }

    [Fact]
    public void Uptime_counts_only_watched_time()
    {
        List<ServiceEvent> saved =
        [
            new(T0, "A", ServiceStatus.Up, null), new(T0.AddHours(3), "A", ServiceStatus.Down, "x"),
            new(T0.AddHours(4), "A", ServiceStatus.Unknown, null), new(T0.AddHours(10), "A", ServiceStatus.Up, null),
        ];
        var s = new Board(Options, saved).View(T0.AddHours(10)).Services[0];
        Assert.Equal(75, s.Uptime24h);
        Assert.Null(new Board(Options).View(T0).Services[0].Uptime24h);
    }

    [Theory]
    [InlineData(200, """{"status":"UP","components":{"db":{"status":"UP","details":{"database":"Oracle"}}}}""", ServiceStatus.Up, null)]
    [InlineData(503, """{"status":"DOWN","components":{"db":{"status":"DOWN"},"ping":{"status":"UP"}}}""", ServiceStatus.Down, "db")]
    [InlineData(503, """{"status":"OUT_OF_SERVICE"}""", ServiceStatus.Down, "HTTP 503")]
    [InlineData(200, """{"status":"DEGRADED","components":{"outbox":{"status":"DEGRADED"}}}""", ServiceStatus.Degraded, "outbox")]
    [InlineData(200, "Healthy", ServiceStatus.Up, null)]
    [InlineData(200, """[1]""", ServiceStatus.Up, null)]
    [InlineData(302, "", ServiceStatus.Down, "HTTP 302")]
    [InlineData(401, """{"status":401,"title":"Unauthorized"}""", ServiceStatus.Down, "HTTP 401")]
    public void Reads_answers_from_dotnet_spring_and_plain_services(int http, string body, ServiceStatus status, string? detail)
    {
        var r = HealthChecker.Read(http, body);
        Assert.Equal((status, detail), (r.Status, r.Detail));
    }

    [Fact]
    public void Alert_text_has_both_languages_and_is_encoded()
    {
        using var m = EmailAlerts.Compose([new(T0, "A", ServiceStatus.Down, "<b>x")], "a@x.test", ["b@x.test"], "https://portal/health");
        Assert.StartsWith("A is DOWN | ", m.Subject);
        Assert.Contains("متوقفة", m.HtmlBody);
        Assert.DoesNotContain("<b>x", m.HtmlBody);
    }
}

[Collection("platform")]
public class ActuatorTests(TestPlatform p)
{
    [Fact]
    public async Task Health_hides_reasons_from_strangers()
    {
        var open = await p.Files.CreateClient().JsonAsync("/actuator/health");
        Assert.Equal("UP", open.GetProperty("components").GetProperty("database").GetProperty("status").GetString());
        Assert.DoesNotContain("details", open.ToString());
        var full = await p.Files.As(App("monitor")).JsonAsync("/actuator/health");
        Assert.True(full.GetProperty("components").GetProperty("storage").GetProperty("details").TryGetProperty("freeGigabytes", out _));
    }

    [Fact]
    public async Task Info_needs_a_role()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await p.Audit.CreateClient().GetAsync("/actuator/info")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Audit.As(User("x")).GetAsync("/actuator/info")).StatusCode);
        var info = await p.Audit.As(User("op", PlatformRoles.Operator)).JsonAsync("/actuator/info");
        Assert.Equal("AuditService", info.GetProperty("name").GetString());
        Assert.StartsWith("0.1.0", info.GetProperty("version").GetString());
    }

    [Fact]
    public async Task Undelivered_messages_make_a_service_degraded_but_still_ready()
    {
        var id = Guid.NewGuid();
        await using var scope = p.Portal.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PortalDb>();
        db.Outbox.Add(new OutboxMessage { Id = id, Kind = "audit", Payload = "{}", State = OutboxState.Dead, CreatedAt = DateTime.UtcNow, NextAttemptAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        try
        {
            var health = await p.Portal.CreateClient().JsonAsync("/actuator/health");
            Assert.Equal("DEGRADED", health.GetProperty("status").GetString());
            Assert.Equal(HttpStatusCode.OK, (await p.Portal.CreateClient().GetAsync("/health/ready")).StatusCode);
        }
        finally { await db.Outbox.Where(m => m.Id == id).ExecuteDeleteAsync(); }
    }

    [Fact]
    public async Task Any_dotnet_app_can_offer_the_same_endpoint()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddHealthChecks().AddCheck("queue", () => HealthCheckResult.Unhealthy("secret reason"));
        await using var app = builder.Build();
        app.MapActuator();
        await app.StartAsync();
        var res = await app.GetTestClient().GetAsync("/actuator/health");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        Assert.DoesNotContain("secret", body);
        Assert.Equal((ServiceStatus.Down, "queue"), (HealthChecker.Read(503, body).Status, HealthChecker.Read(503, body).Detail));
    }

    [Fact]
    public async Task Failed_sign_in_does_not_make_a_healthy_service_look_down()
    {
        await using var monitor = new WebApplicationFactory<Board>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("Monitor:IntervalSeconds", "3600");
            b.UseSetting("Monitor:HistoryFile", "");
            b.ConfigureTestServices(s =>
            {
                s.AddHttpClient(HealthChecker.WithToken).ConfigurePrimaryHttpMessageHandler(() => new NoSignIn());
                s.AddHttpClient(HealthChecker.Plain).ConfigurePrimaryHttpMessageHandler(p.Audit.Server.CreateHandler);
            });
        });
        var checker = monitor.Services.GetRequiredService<HealthChecker>();
        var (result, _, info) = await checker.CheckAsync(new WatchedService { Name = "Audit", Url = "http://audit/actuator/health", SendToken = true }, default);
        Assert.Equal(ServiceStatus.Up, result.Status);
        Assert.Null(info);
    }

    private sealed class NoSignIn : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("no token");
    }

    [Theory]
    [InlineData(false, HealthStatus.Unhealthy)]
    [InlineData(true, HealthStatus.Healthy)]
    public async Task Portal_notices_missing_angular_files(bool present, HealthStatus expected)
    {
        var root = Directory.CreateTempSubdirectory("webroot-").FullName;
        try
        {
            if (present) await File.WriteAllTextAsync(Path.Combine(root, "index.html"), "x");
            var env = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = "Production", WebRootPath = root }).Environment;
            Assert.Equal(expected, (await new WebAppHealthCheck(env).CheckHealthAsync(new HealthCheckContext())).Status);
        }
        finally { Directory.Delete(root, true); }
    }

    private sealed class Alerts : IAlertSender
    {
        public bool Broken = true;
        public List<ServiceEvent> Sent { get; } = [];
        public Task SendAsync(IReadOnlyList<ServiceEvent> changes, CancellationToken ct)
        {
            if (Broken) throw new HttpRequestException("mail server down");
            Sent.AddRange(changes);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Monitor_reports_real_services_and_resends_alerts_that_failed()
    {
        var alerts = new Alerts();
        await using var monitor = new WebApplicationFactory<Board>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("Monitor:IntervalSeconds", "3600");
            b.UseSetting("Monitor:HistoryFile", "");
            b.UseSetting("Monitor:Services:0:Url", "http://127.0.0.1:9/nobody-listens-here");
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton<IAlertSender>(alerts);
                s.AddHttpClient(HealthChecker.WithToken).ConfigurePrimaryHttpMessageHandler(p.Audit.Server.CreateHandler);
            });
        });
        Assert.Equal(HttpStatusCode.Forbidden, (await monitor.As(User("x")).GetAsync("/api/status")).StatusCode);

        var operations = monitor.As(User("op", PlatformRoles.Operator));
        for (var i = 0; i < 2; i++) (await operations.PostAsync("/api/status/check", null)).EnsureSuccessStatusCode();
        var view = await operations.JsonAsync("/api/status");
        Assert.Equal("Down", view.GetProperty("overall").GetString());
        var audit = view.GetProperty("services")[1];
        Assert.Equal("Up", audit.GetProperty("status").GetString());
        Assert.StartsWith("0.1.0", audit.GetProperty("version").GetString());
        Assert.Empty(alerts.Sent);

        alerts.Broken = false;
        for (var i = 0; i < 2; i++) (await operations.PostAsync("/api/status/check", null)).EnsureSuccessStatusCode();
        Assert.Equal(("Sample portal", ServiceStatus.Down), Assert.Single(alerts.Sent.Select(a => (a.Service, a.Status))));
    }
}
