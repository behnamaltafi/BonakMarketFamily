using System;
using System.Text.Json;
using BonakMarket.Messaging.Configuration;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Services;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.Messaging;

[TestFixture]
public sealed class MessageRetryPolicyTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);

    [TestCase(1, 24, 36)]
    [TestCase(2, 48, 72)]
    [TestCase(5, 720, 1080)]
    [TestCase(20, 23040, 34560)]
    public void BackoffIsBoundedWithJitter(int attempt, int minimum, int maximum)
    {
        var decision = new MessageRetryPolicy().Decide(new TimeoutException(), Claim(attempt, 100), true, Now);
        Assert.That(decision.Code, Is.EqualTo("processing_timeout"));
        Assert.That(decision.NextRetryOnUtc, Is.InRange(Now.AddSeconds(minimum), Now.AddSeconds(maximum)));
    }

    [Test]
    public void PermanentAndExhaustedFailuresAreTerminal()
    {
        var policy = new MessageRetryPolicy();
        Assert.That(policy.Decide(new JsonException(), Claim(1, 10), true, Now).NextRetryOnUtc, Is.Null);
        Assert.That(policy.Decide(new PermanentMessageException(), Claim(1, 10), true, Now).NextRetryOnUtc, Is.Null);
        Assert.That(policy.Decide(new MessageRoutingException("message_subscription_not_found"), Claim(1, 10), true, Now).NextRetryOnUtc, Is.Null);
        Assert.That(policy.Decide(new TimeoutException(), Claim(10, 10), true, Now).NextRetryOnUtc, Is.Null);
        Assert.That(policy.Decide(new TimeoutException(), Claim(1, 10), false, Now).NextRetryOnUtc, Is.Null);
    }

    [Test]
    public void FailureCodeDoesNotLeakExceptionText()
    {
        var decision = new MessageRetryPolicy().Decide(new InvalidOperationException("sensitive"), Claim(1, 10), true, Now);
        Assert.That(decision.Code, Is.EqualTo("processing_failed"));
    }

    [Test]
    public void SettingsAreBoundedAndLeaseExceedsTimeout()
    {
        var options = ProcessingOptions.From(new MessagingSettings
        {
            HandlerTimeoutSeconds = 600,
            LockDurationSeconds = 1,
            MaxConcurrentHandlers = 100,
            PollingIntervalSeconds = 0,
            OutboxBatchSize = -1,
            InboxBatchSize = 10000
        });
        Assert.That(options.LeaseSeconds, Is.EqualTo(630));
        Assert.That(options.Concurrency, Is.EqualTo(32));
        Assert.That(options.PollSeconds, Is.EqualTo(1));
        Assert.That(options.OutboxBatchSize, Is.EqualTo(1));
        Assert.That(options.InboxBatchSize, Is.EqualTo(1000));
    }

    private static QueueClaim Claim(int attempt, int max) => new(1, Guid.NewGuid(), attempt, max);
}
