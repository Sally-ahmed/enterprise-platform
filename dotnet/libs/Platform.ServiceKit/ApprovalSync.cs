using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Clients;

namespace Platform.ServiceKit;

/// <summary>Implement this in a portal to keep its records in step with the approvals service. Register one per kind of record.</summary>
public interface IApprovalTracker
{
    /// <summary>Approval ids of records still waiting for a result.</summary>
    Task<List<Guid>> GetOpenAsync(CancellationToken ct);
    /// <summary>Called when an approval finishes. May be called more than once for the same id.</summary>
    Task CompleteAsync(Guid approvalId, ApprovalStatus result, CancellationToken ct);
}

/// <summary>Asks the approvals service for results every few seconds. Polling needs no message broker or inbound firewall rule.</summary>
public class ApprovalSyncWorker(IServiceScopeFactory scopes, ILogger<ApprovalSyncWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await SyncAsync(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogError(e, "Approval sync failed"); }
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task SyncAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var approvals = scope.ServiceProvider.GetRequiredService<ApprovalsClient>();
        foreach (var tracker in scope.ServiceProvider.GetServices<IApprovalTracker>())
            foreach (var ids in (await tracker.GetOpenAsync(ct)).Chunk(200))
                foreach (var done in (await approvals.GetStatusesAsync(ids, ct)).Where(s => s.Status != ApprovalStatus.Pending))
                    await tracker.CompleteAsync(done.Id, done.Status, ct);
    }
}
