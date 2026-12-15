using System;
using System.Text.Json;
using NUnit.Framework;
using BonakMarket.Identity.Contracts;

namespace BonakMarket.Core.Tests.Platform.Identity;

[TestFixture]
public sealed class CustomerRegistrationCommittedMessageTests
{
    [Test]
    public void Registration_envelope_is_stable_and_has_no_phone_or_secret()
    {
        var customerGuid = Guid.NewGuid();
        var message = new CustomerRegistrationCommittedMessage(42, customerGuid, 1);
        var first = message.CreateEnvelope();
        var second = message.CreateEnvelope();
        Assert.That(first, Is.EqualTo(second));
        Assert.That(first.MessageId, Is.Not.EqualTo(customerGuid));
        Assert.That(first.PartitionKey, Is.EqualTo("customer:42"));
        Assert.That(first.StoreId, Is.EqualTo(1));
        Assert.That(message.MatchesEnvelope(first), Is.True);

        using var json = JsonDocument.Parse(first.Payload);
        Assert.That(json.RootElement.GetProperty("customerId").GetInt32(), Is.EqualTo(42));
        Assert.That(json.RootElement.GetProperty("customerGuid").GetGuid(), Is.EqualTo(customerGuid));
        Assert.That(json.RootElement.GetProperty("storeId").GetInt32(), Is.EqualTo(1));
        Assert.That(json.RootElement.TryGetProperty("phone", out _), Is.False);
        Assert.That(json.RootElement.TryGetProperty("otp", out _), Is.False);
    }

    [Test]
    public void Different_identity_or_routing_does_not_match()
    {
        var message = new CustomerRegistrationCommittedMessage(42, Guid.NewGuid(), 1);
        var envelope = message.CreateEnvelope();
        Assert.That(message.MatchesEnvelope(envelope with { StoreId = 2 }), Is.False);
        Assert.That(message.MatchesEnvelope(envelope with { MessageId = Guid.NewGuid() }), Is.False);
        Assert.That(message.MatchesEnvelope(envelope with { PartitionKey = "customer:43" }), Is.False);
        Assert.That(new CustomerRegistrationCommittedMessage(43, message.CustomerGuid, 1).MatchesEnvelope(envelope), Is.False);
        Assert.That(new CustomerRegistrationCommittedMessage(42, Guid.NewGuid(), 1).MatchesEnvelope(envelope), Is.False);
    }
}
