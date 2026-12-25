using System.ComponentModel.DataAnnotations;

namespace MonitorService;

public enum ServiceStatus { Unknown, Up, Degraded, Down }

public record ComponentStatus(string Name, ServiceStatus Status, string? Detail);
public record CheckResult(ServiceStatus Status, string? Detail, IReadOnlyList<ComponentStatus> Components);
public record ServiceInfo(string? Version, DateTime? StartedAt);
public record ServiceEvent(DateTime At, string Service, ServiceStatus Status, string? Detail);

public class WatchedService
{
    [Required] public string Name { get; set; } = "";
    /// <summary>/actuator/health of a .NET or Spring Boot service, or any address that answers 2xx when all is well.</summary>
    [Required, Url] public string Url { get; set; } = "";
    /// <summary>Sends the monitor's own token, to get details and version. Only for the shared services: never send it elsewhere.</summary>
    public bool SendToken { get; set; }
}

public class MonitorOptions
{
    [Range(5, 3600)] public int IntervalSeconds { get; set; } = 30;
    [Range(1, 60)] public int TimeoutSeconds { get; set; } = 10;
    /// <summary>One slow answer should not wake anybody.</summary>
    [Range(1, 20)] public int FailuresBeforeAlert { get; set; } = 2;
    /// <summary>Keeps the history across restarts. Left out, it is kept in memory only.</summary>
    public string? HistoryFile { get; set; }
    public string[] AlertEmails { get; set; } = [];
    [MinLength(1)] public WatchedService[] Services { get; set; } = [];
}

public record ServiceView(
    string Name, ServiceStatus Status, DateTime? Since, DateTime? CheckedAt, long? ResponseMs, string? Detail, string? Version, DateTime? StartedAt,
    IReadOnlyList<ComponentStatus> Components, double? Uptime24h, double? Uptime30d);
public record StatusView(ServiceStatus Overall, DateTime Now, int IntervalSeconds, IReadOnlyList<ServiceView> Services, IReadOnlyList<ServiceEvent> Events);

/// <summary>
/// Current state and history of every watched service. Kept in memory, with changes appended to a file, and on purpose not in a
/// database: the monitor has to keep working when the database is what failed.
/// </summary>
public class Board
{
    private static readonly TimeSpan Keep = TimeSpan.FromDays(31);
    private readonly Lock _lock = new();
    private readonly List<ServiceEvent> _events;
    private readonly Dictionary<string, State> _states;
    private readonly MonitorOptions _options;

    private sealed class State
    {
        public ServiceStatus Status;
        /// <summary>Last real status, also from before a restart, so a restart neither repeats nor loses an alert.</summary>
        public ServiceStatus LastKnown;
        public DateTime? Since;
        public int Different;
        public DateTime? CheckedAt;
        public long? ResponseMs;
        public CheckResult? Last;
        public ServiceInfo? Info;
    }

    public Board(MonitorOptions options, IEnumerable<ServiceEvent>? history = null)
    {
        _options = options;
        _events = [.. (history ?? []).OrderBy(e => e.At)];
        _states = options.Services.ToDictionary(s => s.Name, s =>
        {
            var last = _events.LastOrDefault(e => e.Service == s.Name && e.Status != ServiceStatus.Unknown);
            return new State { LastKnown = last?.Status ?? ServiceStatus.Unknown, Since = last?.At };
        });
    }

    /// <summary>Records one check. Returns the change to save, and whether people should be told.</summary>
    public (ServiceEvent? Change, bool Alert) Apply(string service, CheckResult result, long responseMs, DateTime now, ServiceInfo? info = null)
    {
        lock (_lock)
        {
            var s = _states[service];
            (s.CheckedAt, s.ResponseMs, s.Last, s.Info) = (now, responseMs, result, info ?? s.Info);
            if (result.Status == s.Status)
            {
                s.Different = 0;
                return (null, false);
            }
            // Good news counts at once; bad news has to be seen a few times in a row.
            s.Different++;
            if (result.Status != ServiceStatus.Up && s.Different < _options.FailuresBeforeAlert) return (null, false);

            var alert = result.Status != s.LastKnown && !(s.LastKnown == ServiceStatus.Unknown && result.Status == ServiceStatus.Up);
            if (result.Status != s.LastKnown || s.Since is null) s.Since = now;
            (s.Status, s.LastKnown, s.Different) = (result.Status, result.Status, 0);
            return (Add(new ServiceEvent(now, service, result.Status, result.Detail)), alert);
        }
    }

    /// <summary>Marks the time from now as not watched, so it counts neither for nor against a service.</summary>
    public IReadOnlyList<ServiceEvent> Stop(DateTime now)
    {
        lock (_lock)
            return [.. _states.Where(s => s.Value.Status != ServiceStatus.Unknown).Select(s => Add(new ServiceEvent(now, s.Key, ServiceStatus.Unknown, null)))];
    }

    public StatusView View(DateTime now)
    {
        lock (_lock)
        {
            var services = _options.Services.Select(w =>
            {
                var s = _states[w.Name];
                return new ServiceView(w.Name, s.Status, s.Status == ServiceStatus.Unknown ? null : s.Since, s.CheckedAt, s.ResponseMs, s.Last?.Detail,
                    s.Info?.Version, s.Info?.StartedAt, s.Last?.Components ?? [], Uptime(w.Name, now, TimeSpan.FromDays(1)), Uptime(w.Name, now, TimeSpan.FromDays(30)));
            }).ToList();
            var recent = _events.Where(e => e.Status != ServiceStatus.Unknown).TakeLast(50).Reverse().ToList();
            return new(services.Max(s => s.Status), now, _options.IntervalSeconds, services, recent);
        }
    }

    /// <summary>Percentage of the watched time in which the service answered. Null when it was not watched at all.</summary>
    private double? Uptime(string service, DateTime now, TimeSpan window)
    {
        var from = now - window;
        double up = 0, watched = 0;
        var (status, since) = (ServiceStatus.Unknown, from);
        foreach (var e in _events.Where(e => e.Service == service))
        {
            Count(e.At);
            (status, since) = (e.Status, e.At > from ? e.At : from);
        }
        Count(now);
        return watched > 0 ? Math.Round(100 * up / watched, 2) : null;

        void Count(DateTime until)
        {
            var seconds = (until - since).TotalSeconds;
            if (seconds <= 0 || status == ServiceStatus.Unknown) return;
            watched += seconds;
            if (status != ServiceStatus.Down) up += seconds;
        }
    }

    private ServiceEvent Add(ServiceEvent e)
    {
        _events.Add(e);
        // The newest event before the window still says how the window began, so keep one older event per service.
        var before = e.At - Keep;
        var newest = _events.Where(x => x.At < before).GroupBy(x => x.Service).Select(g => g.Last()).ToHashSet();
        _events.RemoveAll(x => x.At < before && !newest.Contains(x));
        return e;
    }
}
