using Microsoft.Extensions.Options;
using MonitorService;
using Platform.Clients;
using Platform.ServiceKit;

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformHost();
builder.Services.AddOptions<MonitorOptions>().BindConfiguration("Monitor").ValidateDataAnnotations()
    .Validate(o => o.Services.Select(s => s.Name).Distinct().Count() == o.Services.Length, "Monitor:Services: every name must be different.")
    .Validate(o => o.Services.All(s => s.Name.Length > 0 && Uri.TryCreate(s.Url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https"),
        "Monitor:Services: every service needs a Name and an http(s) Url.")
    .ValidateOnStart();

// Redirects are not followed: a redirect to a sign-in page is not a healthy answer, and a token must not travel on.
builder.Services.AddHttpClient(HealthChecker.Plain, Limit).ConfigurePrimaryHttpMessageHandler(NoRedirects);
builder.Services.AddHttpClient(HealthChecker.WithToken, Limit).ConfigurePrimaryHttpMessageHandler(NoRedirects).AddPlatformToken();
builder.Services.AddSingleton<HealthChecker>();
builder.Services.AddSingleton<History>();
builder.Services.AddSingleton<IAlertSender, EmailAlerts>();
builder.Services.AddSingleton(s => new Board(s.GetRequiredService<IOptions<MonitorOptions>>().Value, s.GetRequiredService<History>().Load()));
builder.Services.AddSingleton<MonitorWorker>();
builder.Services.AddHostedService(s => s.GetRequiredService<MonitorWorker>());

var app = builder.Build();
app.UsePlatformService();
var api = app.MapGroup("/api/status").WithTags("Status").RequireAuthorization(Policies.Operator);
api.MapGet("/", (Board board) => board.View(DateTime.UtcNow));
api.MapPost("/check", async (Board board, MonitorWorker worker, CancellationToken ct) =>
{
    await worker.CheckAllAsync(ct);
    return board.View(DateTime.UtcNow);
});
await app.RunAsync();

static void Limit(HttpClient c) => c.MaxResponseContentBufferSize = 256 * 1024;
static HttpMessageHandler NoRedirects() => new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2) };
