using System;
using NUnit.Framework;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public sealed class PaymentRefundTests
{
    private static readonly DateTime Now = new(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc);

    private static PaymentRefund Draft() => new(12, Guid.NewGuid(), 500, 0, 7, Now) { Id = 123 };

    [Test]
    public void Acceptance_does_not_release_amount_or_apply_refund()
    {
        var refund = Draft();
        refund.BeginSubmission(7, Now);
        refund.ObserveSubmission(0, "123456", Now);
        Assert.That(refund.Status, Is.EqualTo(PaymentRefundStatus.Pending));
        Assert.That(refund.HoldsReservation, Is.True);
        Assert.That(refund.BankRequestId, Is.EqualTo((long)int.MaxValue + 123));
        Assert.Throws<InvalidOperationException>(() => refund.BeginSubmission(7, Now));
        Assert.Throws<InvalidOperationException>(() => refund.CancelDraft(7, Now));
    }

    [TestCase(null)]
    [TestCase(43)]
    [TestCase(0)]
    public void Ambiguous_results_hold_reservation(int? code)
    {
        var refund = Draft();
        refund.BeginSubmission(7, Now);
        refund.ObserveSubmission(code, null, Now);
        Assert.That(refund.Status, Is.EqualTo(PaymentRefundStatus.Unknown));
        Assert.That(refund.HoldsReservation, Is.True);
    }

    [Test]
    public void Independent_review_requires_matching_tracking_and_evidence()
    {
        var refund = Draft();
        refund.BeginSubmission(7, Now);
        refund.ObserveSubmission(0, "123456", Now);
        Assert.Throws<InvalidOperationException>(() => refund.Resolve(true, "123456", "report-1", 7, Now));
        Assert.Throws<InvalidOperationException>(() => refund.Resolve(true, "123457", "report-1", 8, Now));
        Assert.Throws<InvalidOperationException>(() => refund.Resolve(true, "123456", "", 8, Now));
        refund.Resolve(true, "123456", "report-1", 8, Now);
        Assert.That(refund.Status, Is.EqualTo(PaymentRefundStatus.Applied));
        Assert.That(refund.HoldsReservation, Is.False);
        Assert.Throws<InvalidOperationException>(() => refund.Resolve(true, "123456", "report-1", 8, Now));
    }

    [Test]
    public void Cancel_draft_without_bank_io_releases_reservation()
    {
        var refund = Draft();
        refund.CancelDraft(7, Now);
        Assert.That(refund.Status, Is.EqualTo(PaymentRefundStatus.Cancelled));
        Assert.That(refund.HoldsReservation, Is.False);
        Assert.Throws<InvalidOperationException>(() => refund.BeginSubmission(7, Now));
    }
}
