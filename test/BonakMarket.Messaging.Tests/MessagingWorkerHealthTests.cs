using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using BonakMarket.Messaging.Configuration;
using BonakMarket.Messaging.Monitoring;
using BonakMarket.Messaging.Services;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.Messaging;

[TestFixture]
public sealed class MessagingWorkerHealthTests
{
    [Test]
    public async Task StartingRunningPausedFailedAndStoppedHaveCorrectHealthStatus()
    {
        var worker = new MessagingWorkerHealth();
        var check = new MessagingHealthCheck(worker);
        var context = new HealthCheckContext();
        Assert.That((await check.CheckHealthAsync(context)).Status, Is.EqualTo(HealthStatus.Degraded));
        var options = ProcessingOptions.From(new MessagingSettings());
        worker.BeginTick(options, DateTime.UtcNow);
        Assert.That((await check.CheckHealthAsync(context)).Status, Is.EqualTo(HealthStatus.Healthy));
        worker.BeginTick(options with { InboxEnabled = false, OutboxEnabled = false }, DateTime.UtcNow);
        Assert.That(worker.Snapshot(DateTime.UtcNow).State, Is.EqualTo("paused"));
        Assert.That((await check.CheckHealthAsync(context)).Status, Is.EqualTo(HealthStatus.Healthy));
        worker.Fail(DateTime.UtcNow);
        Assert.That((await check.CheckHealthAsync(context)).Status, Is.EqualTo(HealthStatus.Degraded));
        worker.Stop();
        Assert.That((await check.CheckHealthAsync(context)).Status, Is.EqualTo(HealthStatus.Unhealthy));
    }

    [Test]
    public void StaleHeartbeatAndProgressAreDistinguished()
    {
        var worker = new MessagingWorkerHealth();
        var now = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);
        worker.BeginTick(ProcessingOptions.From(new MessagingSettings()), now);
        Assert.That(worker.Snapshot(now.AddMinutes(10)).State, Is.EqualTo("stale"));
        worker.Progress(now.AddMinutes(10));
        Assert.That(worker.Snapshot(now.AddMinutes(10)).State, Is.EqualTo("running"));
        worker.SuccessfulTick(now.AddMinutes(11));
        Assert.That(worker.Snapshot(now.AddMinutes(11)).LastSuccessfulTickUtc, Is.EqualTo(now.AddMinutes(11)));
    }
}
