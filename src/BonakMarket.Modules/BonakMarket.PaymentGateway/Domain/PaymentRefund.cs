using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using BonakMarket.Domain;

namespace BonakMarket.PaymentGateway.Domain;

/// <summary>Durable refund intent; unknown or pending bank results reserve their full amount.</summary>
[Table("PaymentRefund")]
public sealed class PaymentRefund : BaseEntity
{
    private PaymentRefund()
    {
    }

    internal PaymentRefund(int paymentAttemptId, Guid idempotencyKey, long amount, long nativeRefundedBefore,
        int createdBy, DateTime utcNow)
    {
        if (paymentAttemptId <= 0 || idempotencyKey == Guid.Empty || amount <= 0 ||
            nativeRefundedBefore < 0 || createdBy <= 0)
        {
            throw new ArgumentException("Invalid refund intent.");
        }

        EnsureUtc(utcNow);
        PaymentAttemptId = paymentAttemptId;
        PublicId = Guid.NewGuid();
        IdempotencyKey = idempotencyKey;
        Amount = amount;
        NativeRefundedBefore = nativeRefundedBefore;
        CreatedBy = createdBy;
        CreatedOnUtc = UpdatedOnUtc = utcNow;
        Status = PaymentRefundStatus.Draft;
        HoldsReservation = true;
        Revision = Guid.NewGuid();
    }

    public int PaymentAttemptId { get; private set; }
    public Guid PublicId { get; private set; }
    public Guid IdempotencyKey { get; private set; }
    /// <summary>Whole rial refund amount, never a customer-currency amount.</summary>
    public long Amount { get; private set; }
    public long NativeRefundedBefore { get; private set; }
    public PaymentRefundStatus Status { get; private set; }
    public bool HoldsReservation { get; private set; }
    public int CreatedBy { get; private set; }
    public int? SubmittedBy { get; private set; }
    public int? ReviewedBy { get; private set; }
    public DateTime CreatedOnUtc { get; private set; }
    public DateTime UpdatedOnUtc { get; private set; }
    public DateTime? SubmittedOnUtc { get; private set; }
    public DateTime? ReviewedOnUtc { get; private set; }
    public int? BankStatus { get; private set; }
    [MaxLength(32)] public string TrackingReference { get; private set; }
    [MaxLength(100)] public string EvidenceReference { get; private set; }
    [ConcurrencyCheck] public Guid Revision { get; private set; }

    /// <summary>Stable unique request ID derived from the durable identity, outside the sale ID range.</summary>
    [NotMapped]
    public long BankRequestId => Id > 0 ? (long)int.MaxValue + Id : 0;

    internal void BeginSubmission(int actorId, DateTime now)
    {
        if (Status != PaymentRefundStatus.Draft || !HoldsReservation || BankRequestId == 0 || actorId <= 0)
        {
            throw new InvalidOperationException("A saved draft is required.");
        }

        EnsureUtc(now);
        SubmittedBy = actorId;
        SubmittedOnUtc = now;
        MoveTo(PaymentRefundStatus.Submitting, now);
    }

    internal void ObserveSubmission(int? bankStatus, string trackingReference, DateTime now)
    {
        if (Status != PaymentRefundStatus.Submitting || !HoldsReservation)
        {
            throw new InvalidOperationException("A committed submission claim is required.");
        }

        EnsureUtc(now);
        BankStatus = bankStatus;
        TrackingReference = IsTrackingReference(trackingReference) ? trackingReference : null;
        MoveTo(bankStatus == 0 && TrackingReference != null ? PaymentRefundStatus.Pending : PaymentRefundStatus.Unknown, now);
    }

    internal void CancelDraft(int actorId, DateTime now)
    {
        if (Status != PaymentRefundStatus.Draft || actorId <= 0 || !HoldsReservation)
        {
            throw new InvalidOperationException("Only a draft can be cancelled.");
        }

        EnsureUtc(now);
        ReviewedBy = actorId;
        ReviewedOnUtc = now;
        HoldsReservation = false;
        MoveTo(PaymentRefundStatus.Cancelled, now);
    }

    /// <summary>Records independently reviewed final provider evidence, not an initial bank acknowledgement.</summary>
    internal void Resolve(bool completed, string trackingReference, string evidenceReference, int reviewer, DateTime now)
    {
        if (Status is not (PaymentRefundStatus.Submitting or PaymentRefundStatus.Pending or PaymentRefundStatus.Unknown) ||
            !HoldsReservation || reviewer <= 0 || reviewer == SubmittedBy ||
            !SubmittedBy.HasValue || !SubmittedOnUtc.HasValue || !IsEvidenceReference(evidenceReference) ||
            (completed && !IsTrackingReference(trackingReference)) ||
            (trackingReference != null && !IsTrackingReference(trackingReference)) ||
            (TrackingReference != null && TrackingReference != trackingReference))
        {
            throw new InvalidOperationException("Independent final bank evidence is required.");
        }

        EnsureUtc(now);
        TrackingReference = trackingReference;
        EvidenceReference = evidenceReference;
        ReviewedBy = reviewer;
        ReviewedOnUtc = now;
        HoldsReservation = false;
        MoveTo(completed ? PaymentRefundStatus.Applied : PaymentRefundStatus.Rejected, now);
    }

    internal static bool IsTrackingReference(string value)
        => !string.IsNullOrEmpty(value) && value.Length <= 19 && value[0] != '0' && value.All(char.IsAsciiDigit);

    internal static bool IsEvidenceReference(string value)
        => !string.IsNullOrEmpty(value) && value.Length <= 100 &&
            value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    private void MoveTo(PaymentRefundStatus status, DateTime now)
    {
        Status = status;
        UpdatedOnUtc = now;
        Revision = Guid.NewGuid();
    }

    private static void EnsureUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("UTC is required.");
        }
    }
}
