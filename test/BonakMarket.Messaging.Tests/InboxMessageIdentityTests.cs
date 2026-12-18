using System;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;
using BonakMarket.Messaging.Services;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.Messaging;

[TestFixture]
public sealed class InboxMessageIdentityTests
{
    [Test]
    public void DuplicateIdentityIgnoresProcessingState()
    {
        var message = CreateInbox();
        var envelope = MessageEnvelopeMapper.From(message);

        message.Status = InboxStatus.Processed;
        message.AttemptCount = 3;
        message.ProcessedOnUtc = DateTime.UtcNow;
        Assert.That(InboxMessageIdentity.Matches(message, envelope), Is.True);
    }

    [Test]
    public void RejectsChangedImmutableEnvelope()
    {
        var message = CreateInbox();
        var envelope = MessageEnvelopeMapper.From(message);
        var conflicts = new MessageEnvelope[]
        {
            envelope with { MessageId = Guid.NewGuid() },
            envelope with { MessageType = "other" },
            envelope with { MessageVersion = 2 },
            envelope with { Payload = "{\"id\":2}" },
            envelope with { Headers = "{\"changed\":true}" },
            envelope with { Source = "other" },
            envelope with { CorrelationId = Guid.NewGuid() },
            envelope with { CausationId = Guid.NewGuid() },
            envelope with { PartitionKey = "other" },
            envelope with { StoreId = 2 },
            envelope with { Priority = 3 },
            envelope with { MaxAttempts = 1 },
            envelope with { AvailableOnUtc = message.AvailableOnUtc.AddSeconds(1) }
        };

        foreach (var conflict in conflicts)
        {
            Assert.That(InboxMessageIdentity.Matches(message, conflict), Is.False);
        }
    }

    [Test]
    public void UnscheduledRedeliveryMatchesFirstReceipt()
    {
        var message = CreateInbox();
        Assert.That(InboxMessageIdentity.Matches(message,
            MessageEnvelopeMapper.From(message) with { AvailableOnUtc = null }), Is.True);
    }

    [Test]
    public void StoredSqlDateTimeIsRestoredAsUtcWithoutShiftingTicks()
    {
        var stored = CreateInbox();
        stored.AvailableOnUtc = DateTime.SpecifyKind(stored.AvailableOnUtc, DateTimeKind.Unspecified);
        var envelope = MessageEnvelopeMapper.From(stored);
        Assert.That(envelope.AvailableOnUtc.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
        Assert.That(envelope.AvailableOnUtc.Value.Ticks, Is.EqualTo(stored.AvailableOnUtc.Ticks));
        Assert.DoesNotThrow(() => MessageValidation.Validate(envelope, "local"));
    }

    private static InboxMessage CreateInbox() => new()
    {
        MessageId = Guid.NewGuid(),
        MessageType = "test.message",
        MessageVersion = 1,
        Payload = "{\"id\":1}",
        Headers = "{}",
        Source = "tests",
        ConsumerName = "consumer",
        StoreId = 1,
        MaxAttempts = 10,
        AvailableOnUtc = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc)
    };
}
