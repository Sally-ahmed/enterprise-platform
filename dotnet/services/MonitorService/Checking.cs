using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Platform.Clients;

namespace MonitorService;

/// <summary>Asks one service how it is. Understands Actuator answers from .NET and Spring Boot; for anything else the HTTP status decides.</summary>
public class HealthChecker(IHttpClientFactory clients, IOptions<MonitorOptions> options, ILogger<HealthChecker> log)
{
    public const string WithToken = "monitor-token";
    public const string Plain = "monitor-plain";
    private const string HealthPath = "/actuator/health";

    public async Task<(CheckResult Result, long Ms, ServiceInfo? Info)> CheckAsync(WatchedService service, CancellationToken ct)
    {
        if (service.SendToken)
        {
            var answer = await AskAsync(service, withToken: true, ct);
            if (answer.Answered) return (answer.Result, answer.Ms, answer.Info);
            // Perhaps only the monitor's own sign-in failed. That must not make a healthy service look down, so ask again without it.
        }
        var plain = await AskAsync(service, withToken: false, ct);
        if (service.SendToken && plain.Answered) log.LogWarning("{Service} answers, but not with the monitor's token. Check Auth and Platform:Scope", service.Name);
        return (plain.Result, plain.Ms, null);
    }

    private async Task<(bool Answered, CheckResult Result, long Ms, ServiceInfo? Info)> AskAsync(WatchedService service, bool withToken, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(options.Value.TimeoutSeconds));
        var http = clients.CreateClient(withToken ? WithToken : Plain);
        var watch = Stopwatch.StartNew();
        try
        {
            using var answer = await http.GetAsync(service.Url, limit.Token);
            var body = await answer.Content.ReadAsStringAsync(limit.Token);
            var ms = watch.ElapsedMilliseconds;
            return (true, Read((int)answer.StatusCode, body), ms, withToken ? await InfoAsync(http, service, limit.Token) : null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (false, Down($"No answer within {options.Value.TimeoutSeconds} seconds"), watch.ElapsedMilliseconds, null);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            // Nobody listening, name not found, certificate refused, answer too large, or no token from Entra.
            return (false, Down(Short(e.InnerException?.Message ?? e.Message)), watch.ElapsedMilliseconds, null);
        }
    }

    private static CheckResult Down(string detail) => new(ServiceStatus.Down, detail, []);

    public static CheckResult Read(int httpStatus, string body)
    {
        var ok = httpStatus is >= 200 and < 300;
        JsonElement root = default;
        try { root = JsonDocument.Parse(body).RootElement; }
        catch (JsonException) { /* Not an Actuator answer. */ }
        if (StatusOf(root) is not { } status)
        {
            if (!ok) return Down($"HTTP {httpStatus}");
            return new(body.Trim().Equals("Degraded", StringComparison.OrdinalIgnoreCase) ? ServiceStatus.Degraded : ServiceStatus.Up, null, []);
        }

        List<ComponentStatus> components = [];
        if (root.TryGetProperty("components", out var list) && list.ValueKind == JsonValueKind.Object)
            components = [.. list.EnumerateObject().Select(c => new ComponentStatus(c.Name, StatusOf(c.Value) ?? ServiceStatus.Unknown, DetailsOf(c.Value)))];
        if (!ok && status == ServiceStatus.Up) status = ServiceStatus.Down;
        var bad = components.Where(c => c.Status is ServiceStatus.Down or ServiceStatus.Degraded).Select(c => c.Name).ToList();
        var detail = (status, bad.Count) switch
        {
            (ServiceStatus.Up, _) => null,
            (_, 0) => $"HTTP {httpStatus}",
            _ => string.Join(", ", bad),
        };
        return new(status, detail, components);
    }

    private static ServiceStatus? StatusOf(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("status", out var s) || s.ValueKind != JsonValueKind.String) return null;
        return s.GetString()!.ToUpperInvariant() switch
        {
            "UP" or "OK" or "HEALTHY" => ServiceStatus.Up,
            "DOWN" or "OUT_OF_SERVICE" or "UNHEALTHY" => ServiceStatus.Down,
            _ => ServiceStatus.Degraded,
        };
    }

    private static string? DetailsOf(JsonElement component)
    {
        if (component.ValueKind != JsonValueKind.Object || !component.TryGetProperty("details", out var d) || d.ValueKind != JsonValueKind.Object) return null;
        var parts = d.EnumerateObject().Where(p => p.Value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
            .Select(p => p.Name == "description" ? p.Value.ToString() : $"{p.Name}: {p.Value}");
        return Short(string.Join(" · ", parts));
    }

    private static string Short(string s) => s.Length > 300 ? s[..300] : s;

    private static async Task<ServiceInfo?> InfoAsync(HttpClient http, WatchedService service, CancellationToken ct)
    {
        if (!service.Url.EndsWith(HealthPath, StringComparison.OrdinalIgnoreCase)) return null;
        try { return await http.GetFromJsonAsync<ServiceInfo>($"{service.Url[..^HealthPath.Length]}/actuator/info", PlatformJson.Options, ct); }
        catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException) { return null; } // Nice to have only.
    }
}

/// <summary>Checks everything on a timer, saves changes and sends alerts.</summary>
public class MonitorWorker(Board board, HealthChecker checker, History history, IAlertSender alerts, IOptions<MonitorOptions> options, ILogger<MonitorWorker> log)
    : BackgroundService
{
    private const int MaxWaiting = 200;
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly List<ServiceEvent> _unsent = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.IntervalSeconds));
        try
        {
            do
            {
                try { await CheckAllAsync(stoppingToken); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogError(e, "Check pass failed"); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { /* Stopping. */ }
        history.Append(board.Stop(DateTime.UtcNow));
    }

    public async Task CheckAllAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            await Task.WhenAll(options.Value.Services.Select(s => CheckOneAsync(s, ct)));
            await SendAlertsAsync(ct);
        }
        finally { _one.Release(); }
    }

    private async Task CheckOneAsync(WatchedService service, CancellationToken ct)
    {
        var (result, ms, info) = await checker.CheckAsync(service, ct);
        var (change, alert) = board.Apply(service.Name, result, ms, DateTime.UtcNow, info);
        if (change is null) return;
        log.Log(change.Status == ServiceStatus.Up ? LogLevel.Information : LogLevel.Warning, "{Service} is {Status}. {Detail}", change.Service, change.Status, change.Detail);
        history.Append([change]);
        if (!alert) return;
        lock (_unsent)
            if (_unsent.Count < MaxWaiting) _unsent.Add(change);
    }

    // One e-mail for everything that changed together. If the mail server is unreachable, the same alerts go out later.
    private async Task SendAlertsAsync(CancellationToken ct)
    {
        List<ServiceEvent> now;
        lock (_unsent) now = [.. _unsent.OrderBy(e => e.At)];
        if (now.Count == 0) return;
        try
        {
            await alerts.SendAsync(now, ct);
            lock (_unsent) _unsent.RemoveAll(now.Contains);
        }
        catch (Exception e) when (!ct.IsCancellationRequested) { log.LogError(e, "Alert e-mail failed; {Count} waiting", now.Count); }
    }

    public override void Dispose()
    {
        _one.Dispose();
        base.Dispose();
        GC.SuppressFinalize(this);
    }
}

/// <summary>One line of JSON for each change.</summary>
public class History(IOptions<MonitorOptions> options, ILogger<History> log)
{
    private readonly Lock _lock = new();

    public IReadOnlyList<ServiceEvent> Load()
    {
        if (options.Value.HistoryFile is not { Length: > 0 } file || !File.Exists(file)) return [];
        List<ServiceEvent> events = [];
        foreach (var line in File.ReadLines(file))
        {
            // A line cut short by a power failure should not stop the monitor.
            try { if (JsonSerializer.Deserialize<ServiceEvent>(line, PlatformJson.Options) is { } saved) events.Add(saved); }
            catch (JsonException e) { log.LogWarning(e, "Skipped a damaged line in the history file"); }
        }
        return events;
    }

    public void Append(IReadOnlyList<ServiceEvent> events)
    {
        if (options.Value.HistoryFile is not { Length: > 0 } file || events.Count == 0) return;
        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
                File.AppendAllLines(file, events.Select(e => JsonSerializer.Serialize(e, PlatformJson.Options)));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogError(e, "The history file cannot be written"); }
    }
}
