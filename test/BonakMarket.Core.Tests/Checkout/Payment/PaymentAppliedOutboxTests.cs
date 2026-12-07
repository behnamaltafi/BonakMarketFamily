using System;
using System.Text.Json;
using NUnit.Framework;
using BonakMarket.PaymentGateway.Contracts;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public class PaymentAppliedOutboxTests
{
    private static readonly DateTime Now = new(2026, 12, 4, 18, 0, 0, DateTimeKind.Utc);

    private static PaymentAttempt Verified()
    {
        var attempt = new PaymentAttempt(42, 1, "Payments.PardakhtNovin", Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), 1000m, "IRR", PaymentAmountUnit.Rial, Now);
        attempt.BindOrderIdentity(Guid.NewGuid(), 7, Now);
        attempt.BeginInitiation(Now);
        attempt.RecordAuthority("synthetic-secret-token", null, Now);
        attempt.BeginVerification(Now);
        attempt.RecordVerifiedPayment(attempt.Authority, "synthetic-rrn", 1000, PaymentAmountUnit.Rial, Now);
        return attempt;
    }

    [Test]
    public void Event_is_stable_and_excludes_payment_credentials_and_customer_data()
    {
        var attempt = Verified();
        attempt.MarkApplied(Now);
        var first = PaymentAppliedOutbox.Create(attempt);
        var second = PaymentAppliedOutbox.Create(attempt);
        Assert.That(first, Is.EqualTo(second));
        Assert.That(first.MessageId, Is.EqualTo(attempt.PublicId));
        Assert.That(first.MessageType, Is.EqualTo(PaymentAppliedMessage.MessageType));
        Assert.That(first.CorrelationId, Is.EqualTo(attempt.PublicId));
        Assert.That(first.PartitionKey, Is.EqualTo("order:42"));
        Assert.That(first.Headers, Is.Null);

        using var json = JsonDocument.Parse(first.Payload);
        var root = json.RootElement;
        Assert.That(root.GetProperty("amount").GetInt64(), Is.EqualTo(1000L));
        Assert.That(root.GetProperty("currencyCode").GetString(), Is.EqualTo("IRR"));
        Assert.That(root.GetProperty("paymentId").GetGuid(), Is.EqualTo(attempt.PublicId));
        Assert.That(first.Payload, Does.Not.Contain(attempt.Authority));
        Assert.That(first.Payload, Does.Not.Contain(attempt.ReferenceId));
        Assert.That(root.TryGetProperty("customerId", out _), Is.False);
        Assert.That(root.TryGetProperty("merchantAccountId", out _), Is.False);
        Assert.That(root.TryGetProperty("merchantConfigurationId", out _), Is.False);
    }

    [Test]
    public void Verified_but_unapplied_or_review_payment_cannot_create_event()
    {
        var attempt = Verified();
        Assert.Throws<InvalidOperationException>(() => PaymentAppliedOutbox.Create(attempt));
        attempt.MarkRequiresReview(Now);
        Assert.Throws<InvalidOperationException>(() => PaymentAppliedOutbox.Create(attempt));
    }
}
