using System;
using NUnit.Framework;
using BonakMarket.Messaging.Services;
using BonakMarket.Scheduling;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class NotificationTaskStatusTests
{
    [Test]
    public void Scheduler_state_distinguishes_missing_disabled_running_and_completed()
    {
        var task = new TaskDescriptor { Enabled = true, NextRunUtc = DateTime.UtcNow.AddMinutes(15) };
        var now = DateTime.UtcNow;
        Assert.That(NotificationTaskStatusReader.Describe("SavedList", null, null).State, Is.EqualTo("missing"));
        Assert.That(NotificationTaskStatusReader.Describe("SavedList", task, null).State, Is.EqualTo("pending"));
        var last = new TaskExecutionInfo { StartedOnUtc = now, IsRunning = true };
        Assert.That(NotificationTaskStatusReader.Describe("SavedList", task, last).State, Is.EqualTo("running"));
        last.IsRunning = false;
        last.FinishedOnUtc = now;
        Assert.That(NotificationTaskStatusReader.Describe("SavedList", task, last).State, Is.EqualTo("failed"));
        last.SucceededOnUtc = now;
        Assert.That(NotificationTaskStatusReader.Describe("SavedList", task, last).State, Is.EqualTo("succeeded"));
        task.Enabled = false;
        Assert.That(NotificationTaskStatusReader.Describe("SavedList", task, last).State, Is.EqualTo("disabled"));
    }
}
