using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Clients;

namespace Platform.ServiceKit;

/// <summary>
/// Queues audit events, notifications and approval submits. Call before SaveChanges: the message is stored with
/// your data, so it is sent if, and only if, your change was saved. Delivery is at-least-once; receivers ignore repeats.
/// </summary>
public static class OutboxExtensions
{
    public static void Notify(this PlatformDbContext db, string templateKey, Dictionary<string, string> data,
        string? userId = null, string? role = null, string? email = null, string? link = null)
    {
        var id = Guid.NewGuid();
        db.Enqueue(id, "notification", new SendNotification(id, templateKey, userId, role, email, data, link));
    }

    public static void Audit(this PlatformDbContext db, CurrentUser actor, string action, string entityType, string entityId, object? details = null)
    {
        var id = Guid.NewGuid();
        db.Enqueue(id, "audit", new AuditEventDto(id, DateTime.UtcNow, actor.Id, actor.Name, action, entityType, entityId,
            details is null ? null : JsonSerializer.Serialize(details, PlatformJson.Options), Activity.Current?.TraceId.ToString()));
    }

    public static void SubmitApproval(this PlatformDbContext db, SubmitApproval request) => db.Enqueue(Guid.NewGuid(), "approval", request);

    private static void Enqueue(this PlatformDbContext db, Guid id, string kind, object payload) => db.Outbox.Add(new OutboxMessage
    {
        Id = id, Kind = kind, Payload = JsonSerializer.Serialize(payload, PlatformJson.Options),
        CreatedAt = DateTime.UtcNow, NextAttemptAt = DateTime.UtcNow,
    });
}

internal class OutboxWorker<TDb>(IServiceScopeFactory scopes, ILogger<OutboxWorker<TDb>> log) : BackgroundService where TDb : PlatformDbContext
{
    private const int MaxAttempts = 12;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var lastCleanup = DateTime.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            var sent = 0;
            try
            {
                sent = await SendBatchAsync(stoppingToken);
                if (DateTime.UtcNow - lastCleanup > TimeSpan.FromHours(1))
                {
                    lastCleanup = DateTime.UtcNow;
                    await CleanupAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e) { log.LogError(e, "Outbox pass failed"); }
            if (sent == 0) await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task<int> SendBatchAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDb>();
        var now = DateTime.UtcNow;
        var batch = await db.Outbox.AsNoTracking()
            .Where(m => m.State == OutboxState.Pending && m.NextAttemptAt <= now)
            .OrderBy(m => m.NextAttemptAt).Take(20).ToListAsync(ct);

        foreach (var m in batch)
        {
            // Claim: only one replica can move NextAttemptAt on from the value we read.
            var lease = DateTime.UtcNow.AddMinutes(3);
            var claimed = await db.Outbox
                .Where(x => x.Id == m.Id && x.State == OutboxState.Pending && x.Attempts == m.Attempts && x.NextAttemptAt <= now)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.NextAttemptAt, lease).SetProperty(x => x.Attempts, m.Attempts + 1), ct);
            if (claimed == 0) continue;

            try
            {
                await DispatchAsync(scope.ServiceProvider, m, ct);
                await db.Outbox.Where(x => x.Id == m.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.State, OutboxState.Done), ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                var dead = m.Attempts + 1 >= MaxAttempts;
                var next = DateTime.UtcNow.AddSeconds(Math.Min(3600, 5 * Math.Pow(2, m.Attempts)));
                var error = e.Message.Length > 1000 ? e.Message[..1000] : e.Message;
                await db.Outbox.Where(x => x.Id == m.Id).ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.State, dead ? OutboxState.Dead : OutboxState.Pending)
                    .SetProperty(x => x.NextAttemptAt, next).SetProperty(x => x.LastError, error), ct);
                log.Log(dead ? LogLevel.Error : LogLevel.Warning, e, "Outbox {Kind} {Id} failed (attempt {Attempt}{Dead})",
                    m.Kind, m.Id, m.Attempts + 1, dead ? ", giving up" : "");
            }
        }
        return batch.Count;
    }

    private static Task DispatchAsync(IServiceProvider sp, OutboxMessage m, CancellationToken ct)
    {
        T Read<T>() => JsonSerializer.Deserialize<T>(m.Payload, PlatformJson.Options)!;
        return m.Kind switch
        {
            "audit" => sp.GetRequiredService<AuditClient>().WriteAsync(Read<AuditEventDto>(), ct),
            "notification" => sp.GetRequiredService<NotificationsClient>().SendAsync(Read<SendNotification>(), ct),
            "approval" => sp.GetRequiredService<ApprovalsClient>().SubmitAsync(Read<SubmitApproval>(), ct),
            _ => throw new InvalidOperationException($"Unknown outbox kind {m.Kind}."),
        };
    }

    private async Task CleanupAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var before = DateTime.UtcNow.AddDays(-7);
        await scope.ServiceProvider.GetRequiredService<TDb>().Outbox
            .Where(m => m.State == OutboxState.Done && m.CreatedAt < before).ExecuteDeleteAsync(ct);
    }
}
