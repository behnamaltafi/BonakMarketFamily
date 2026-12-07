using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BonakMarket.Messaging.Monitoring;

internal sealed class MessagingHealthCheck(MessagingWorkerHealth worker) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = worker.Snapshot(DateTime.UtcNow);
        // Intentional operator pause is not a host outage.
        var result = snapshot.State switch
        {
            "running" or "paused" => HealthCheckResult.Healthy(snapshot.State),
            "stale" or "stopped" => HealthCheckResult.Unhealthy(snapshot.State),
            _ => HealthCheckResult.Degraded(snapshot.State)
        };

        return Task.FromResult(result);
    }
}
