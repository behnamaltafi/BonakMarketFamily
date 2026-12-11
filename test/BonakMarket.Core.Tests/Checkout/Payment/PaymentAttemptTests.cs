using System;
using NUnit.Framework;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public class PaymentAttemptTests
{
    private static readonly DateTime Now = new(2026, 12, 4, 18, 0, 0, DateTimeKind.Utc);

    private static PaymentAttempt Create(decimal amount = 1000m, PaymentAmountUnit unit = PaymentAmountUnit.Rial,
        string currency = "IRR")
        => new(1, 1, "Payments.Test", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), amount, currency, unit, Now);

    private static PaymentAttempt Awaiting()
    {
        var attempt = Create();
        attempt.BeginInitiation(Now);
        attempt.RecordAuthority("authority", Now.AddMinutes(10), Now);
        return attempt;
    }

    [Test]
    public void Native_amount_is_converted_exactly()
    {
        var attempt = Create(1000m, PaymentAmountUnit.Toman);
        Assert.That(attempt.Amount, Is.EqualTo(1000L));
        Assert.That(attempt.GatewayAmount, Is.EqualTo(100L));
        Assert.That(attempt.CurrencyCode, Is.EqualTo("IRR"));
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(1.5)]
    public void Invalid_order_total_is_rejected(double total)
        => Assert.Throws<ArgumentException>(() => Create((decimal)total));

    [Test]
    public void Checkout_and_durable_attempt_accept_the_same_exact_rial_boundary()
    {
        foreach (var amount in new[] { 1m, 1001m, (decimal)long.MaxValue })
        {
            Assert.That(OnlineCheckoutPolicy.IsValidAmount(amount, "IRR"), Is.True);
            Assert.That(Create(amount).Amount, Is.EqualTo(decimal.ToInt64(amount)));
        }

        foreach (var amount in new[] { 0m, -1m, 0.1m, 1000.5m, (decimal)long.MaxValue + 1m, decimal.MaxValue })
        {
            Assert.That(OnlineCheckoutPolicy.IsValidAmount(amount, "IRR"), Is.False);
            Assert.Throws<ArgumentException>(() => Create(amount));
        }

        foreach (var code in new[] { "IRT", "irr", "USD", "", null })
        {
            Assert.That(OnlineCheckoutPolicy.IsValidAmount(1000m, code), Is.False);
            Assert.Throws<ArgumentException>(() => Create(1000m, currency: code));
        }
    }

    [Test]
    public void Unsupported_currency_and_inexact_conversion_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => Create(1000m, currency: "USD"));
        Assert.Throws<ArgumentException>(() => Create(1001m, PaymentAmountUnit.Toman));
    }

    [Test]
    public void Unknown_preserves_reservation_and_cannot_reinitiate()
    {
        var attempt = Create();
        attempt.BeginInitiation(Now);
        attempt.MarkUnknown(Now);
        Assert.That(attempt.HoldsOrderReservation, Is.True);
        Assert.Throws<InvalidOperationException>(() => attempt.BeginInitiation(Now));
        Assert.Throws<InvalidOperationException>(() => attempt.BeginVerification(Now));
    }

    [Test]
    public void Verification_rejects_mismatched_amount_unit_and_authority()
    {
        var attempt = Awaiting();
        Assert.Throws<InvalidOperationException>(() =>
            attempt.RecordVerifiedPayment("other", "reference", 1000, PaymentAmountUnit.Rial, Now));
        Assert.Throws<InvalidOperationException>(() =>
            attempt.RecordVerifiedPayment("authority", "reference", 999, PaymentAmountUnit.Rial, Now));
        Assert.Throws<InvalidOperationException>(() =>
            attempt.RecordVerifiedPayment("authority", "reference", 1000, PaymentAmountUnit.Toman, Now));
        Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.AwaitingPayment));
    }

    [Test]
    public void Bank_success_is_not_order_settlement_and_keeps_reservation()
    {
        var attempt = Awaiting();
        attempt.BeginVerification(Now);
        attempt.RecordVerifiedPayment("authority", "reference", 1000, PaymentAmountUnit.Rial, Now);
        Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
        Assert.That(attempt.ApplicationStatus, Is.EqualTo(PaymentApplicationStatus.NotApplied));
        Assert.That(attempt.HoldsOrderReservation, Is.True);
        attempt.MarkApplied(Now);
        Assert.That(attempt.ApplicationStatus, Is.EqualTo(PaymentApplicationStatus.Applied));
        Assert.That(attempt.HoldsOrderReservation, Is.True);
    }

    [Test]
    public void Duplicate_success_does_not_change_revision_and_conflict_is_rejected()
    {
        var attempt = Awaiting();
        attempt.RecordVerifiedPayment("authority", "reference", 1000, PaymentAmountUnit.Rial, Now);
        var revision = attempt.Revision;
        attempt.RecordVerifiedPayment("authority", "reference", 1000, PaymentAmountUnit.Rial, Now.AddMinutes(1));
        Assert.That(attempt.Revision, Is.EqualTo(revision));
        Assert.Throws<InvalidOperationException>(() =>
            attempt.RecordVerifiedPayment("authority", "different", 1000, PaymentAmountUnit.Rial, Now));
        Assert.Throws<InvalidOperationException>(() => attempt.RecordDefinitiveFailure(PaymentAttemptStatus.Failed, Now));
    }

    [Test]
    public void Late_success_is_preserved_without_reclaiming_reservation()
    {
        var attempt = Awaiting();
        attempt.RecordDefinitiveFailure(PaymentAttemptStatus.Expired, Now);
        Assert.That(attempt.HoldsOrderReservation, Is.False);
        attempt.RecordVerifiedPayment("authority", "reference", 1000, PaymentAmountUnit.Rial, Now.AddMinutes(1));
        Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
        Assert.That(attempt.ApplicationStatus, Is.EqualTo(PaymentApplicationStatus.RequiresReview));
        Assert.That(attempt.HoldsOrderReservation, Is.False);
        Assert.Throws<InvalidOperationException>(() => attempt.MarkApplied(Now));
    }

    [Test]
    public void Authority_cannot_change_after_ambiguous_verification()
    {
        var attempt = Awaiting();
        attempt.BeginVerification(Now);
        attempt.MarkUnknown(Now);
        Assert.Throws<InvalidOperationException>(() => attempt.RecordAuthority("different", null, Now));
        Assert.That(attempt.Authority, Is.EqualTo("authority"));
    }

    [Test]
    public void Confirmation_observation_never_applies_or_releases_payment()
    {
        var attempt = Awaiting();
        attempt.BeginVerification(Now);
        attempt.RecordConfirmationObservation(0, "1234", 1000, true, Now.AddMinutes(1));

        Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Unknown));
        Assert.That(attempt.ConfirmationStartedOnUtc, Is.EqualTo(Now));
        Assert.That(attempt.ConfirmationReferenceId, Is.EqualTo("1234"));
        Assert.That(attempt.ConfirmationReportedAmount, Is.EqualTo(1000L));
        Assert.That(attempt.ConfirmationMatchesRequest, Is.True);
        Assert.That(attempt.ReferenceId, Is.Null);
        Assert.That(attempt.VerifiedOnUtc, Is.Null);
        Assert.That(attempt.ApplicationStatus, Is.EqualTo(PaymentApplicationStatus.NotApplied));
        Assert.That(attempt.HoldsOrderReservation, Is.True);
        Assert.Throws<InvalidOperationException>(() => attempt.BeginVerification(Now));
        Assert.Throws<InvalidOperationException>(() => attempt.RecordAuthority("authority", null, Now));
        Assert.Throws<InvalidOperationException>(() => attempt.MarkApplied(Now));
    }

    [Test]
    public void Confirmation_amount_mismatch_is_preserved_as_unverified_evidence()
    {
        var attempt = Awaiting();
        attempt.BeginVerification(Now);
        Assert.Throws<ArgumentException>(() =>
            attempt.RecordConfirmationObservation(0, "1234", 999, true, Now));
        attempt.RecordConfirmationObservation(0, "1234", 999, false, Now);
        Assert.That(attempt.ConfirmationReportedAmount, Is.EqualTo(999L));
        Assert.That(attempt.ConfirmationMatchesRequest, Is.False);
        Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Unknown));
        Assert.Throws<InvalidOperationException>(() =>
            attempt.RecordConfirmationObservation(0, "1234", 1000, true, Now));
    }

    [Test]
    public void Lost_confirmation_response_cannot_reopen_claim()
    {
        var attempt = Awaiting();
        attempt.BeginVerification(Now);
        attempt.RecordConfirmationObservation(null, null, null, null, Now);
        Assert.That(attempt.ConfirmationObservedOnUtc, Is.EqualTo(Now));
        Assert.That(attempt.HoldsOrderReservation, Is.True);
        Assert.Throws<InvalidOperationException>(() => attempt.BeginVerification(Now));
    }

    [Test]
    public void Original_order_identity_is_bound_once_before_initiation()
    {
        var attempt = Create();
        var orderGuid = Guid.NewGuid();
        attempt.BindOrderIdentity(orderGuid, 7, Now);
        Assert.That(attempt.OriginalOrderGuid, Is.EqualTo(orderGuid));
        Assert.That(attempt.OriginalCustomerId, Is.EqualTo(7));
        Assert.Throws<InvalidOperationException>(() => attempt.BindOrderIdentity(Guid.NewGuid(), 8, Now));
        attempt.BeginInitiation(Now);
        Assert.Throws<InvalidOperationException>(() => attempt.BindOrderIdentity(orderGuid, 7, Now));
    }

    [Test]
    public void Callback_candidate_is_immutable_and_never_promoted_to_verified_reference()
    {
        var attempt = Awaiting();
        attempt.BeginVerification(Now, "456");
        Assert.That(attempt.ConfirmationCandidateReferenceId, Is.EqualTo("456"));
        Assert.That(attempt.ReferenceId, Is.Null);
        attempt.RecordConfirmationObservation(0, null, null, false, Now);
        Assert.That(attempt.ConfirmationCandidateReferenceId, Is.EqualTo("456"));
        Assert.That(attempt.ConfirmationReferenceId, Is.Null);
        Assert.That(attempt.ReferenceId, Is.Null);
        Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Unknown));
        Assert.That(attempt.HoldsOrderReservation, Is.True);
        Assert.Throws<InvalidOperationException>(() => attempt.BeginVerification(Now, "457"));
    }

    [Test]
    public void Mutating_transition_changes_concurrency_revision()
    {
        var attempt = Create();
        var revision = attempt.Revision;
        attempt.BeginInitiation(Now);
        Assert.That(attempt.Revision, Is.Not.EqualTo(revision));
    }
}
