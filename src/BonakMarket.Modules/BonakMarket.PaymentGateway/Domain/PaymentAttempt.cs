using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using BonakMarket.Domain;

namespace BonakMarket.PaymentGateway.Domain;

/// <summary>Durable bank intent and verified outcome for a native order.</summary>
[Table("PaymentAttempt")]
public sealed class PaymentAttempt : BaseEntity
{
    private PaymentAttempt()
    {
    }

    /// <summary>Creates an intent from a trusted native order and immutable merchant configuration.</summary>
    public PaymentAttempt(int orderId, int storeId, string providerSystemName, Guid merchantAccountId,
        Guid merchantConfigurationId, Guid idempotencyKey, decimal orderTotal, string currencyCode,
        PaymentAmountUnit gatewayAmountUnit, DateTime utcNow)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(orderId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        if (merchantAccountId == Guid.Empty || merchantConfigurationId == Guid.Empty || idempotencyKey == Guid.Empty)
        {
            throw new ArgumentException("Merchant identity, configuration version and idempotency key are required.");
        }

        if (currencyCode != "IRR" || orderTotal <= 0 || orderTotal != decimal.Truncate(orderTotal) || orderTotal > long.MaxValue)
        {
            throw new ArgumentException("A trusted positive whole-rial order total is required.", nameof(orderTotal));
        }

        EnsureUtc(utcNow);
        OrderId = orderId;
        StoreId = storeId;
        PublicId = Guid.NewGuid();
        MerchantReference = Guid.NewGuid();
        ProviderSystemName = Required(providerSystemName, 128);
        MerchantAccountId = merchantAccountId;
        MerchantConfigurationId = merchantConfigurationId;
        IdempotencyKey = idempotencyKey;
        Amount = decimal.ToInt64(orderTotal);
        CurrencyCode = currencyCode;
        GatewayAmountUnit = gatewayAmountUnit;
        GatewayAmount = gatewayAmountUnit switch
        {
            PaymentAmountUnit.Rial => Amount,
            PaymentAmountUnit.Toman when Amount % 10 == 0 => Amount / 10,
            _ => throw new ArgumentException("Unsupported or inexact provider amount unit.", nameof(gatewayAmountUnit))
        };

        Status = PaymentAttemptStatus.Created;
        ApplicationStatus = PaymentApplicationStatus.NotApplied;
        HoldsOrderReservation = true;
        CreatedOnUtc = UpdatedOnUtc = utcNow;
        Revision = Guid.NewGuid();
    }

    /// <summary>Public, non-sequential identifier; never a substitute for authorization.</summary>
    public Guid PublicId { get; private set; }
    public int OrderId { get; private set; }
    public int StoreId { get; private set; }
    /// <summary>Original native order identity. Null on legacy attempts; never infer it from a later order.</summary>
    public Guid? OriginalOrderGuid { get; private set; }
    public int? OriginalCustomerId { get; private set; }
    [Required, MaxLength(128)] public string ProviderSystemName { get; private set; }
    /// <summary>Stable non-secret account identity across credential rotations.</summary>
    public Guid MerchantAccountId { get; private set; }
    /// <summary>Immutable version of merchant configuration used by this intent.</summary>
    public Guid MerchantConfigurationId { get; private set; }
    public Guid MerchantReference { get; private set; }
    public Guid IdempotencyKey { get; private set; }
    public long Amount { get; private set; }
    [Required, MaxLength(3)] public string CurrencyCode { get; private set; }
    public long GatewayAmount { get; private set; }
    public PaymentAmountUnit GatewayAmountUnit { get; private set; }
    [MaxLength(256)] public string Authority { get; private set; }
    [MaxLength(256)] public string ReferenceId { get; private set; }
    public PaymentAttemptStatus Status { get; private set; }
    public PaymentApplicationStatus ApplicationStatus { get; private set; }
    /// <summary>Unique order reservation, retained through uncertain and successful primary payment outcomes.</summary>
    public bool HoldsOrderReservation { get; private set; }
    public DateTime CreatedOnUtc { get; private set; }
    public DateTime UpdatedOnUtc { get; private set; }
    public DateTime? ExpiresOnUtc { get; private set; }
    public DateTime? VerifiedOnUtc { get; private set; }

    /// <summary>Durable claim for the first confirmation request, never cleared by a timeout.</summary>
    public DateTime? ConfirmationStartedOnUtc { get; private set; }
    /// <summary>Untrusted correlated callback reference captured before any bank confirmation call.</summary>
    [MaxLength(256)] public string ConfirmationCandidateReferenceId { get; private set; }
    public DateTime? ConfirmationObservedOnUtc { get; private set; }
    public int? ConfirmationResponseStatus { get; private set; }
    [MaxLength(256)] public string ConfirmationReferenceId { get; private set; }
    public long? ConfirmationReportedAmount { get; private set; }
    /// <summary>Wire response consistency only; not proof of settlement or verified amount binding.</summary>
    public bool? ConfirmationMatchesRequest { get; private set; }
    [ConcurrencyCheck] public Guid Revision { get; private set; }

    /// <summary>Binds trusted placement identity before a bank request is claimed.</summary>
    internal void BindOrderIdentity(Guid orderGuid, int customerId, DateTime utcNow)
    {
        RequireStatus(PaymentAttemptStatus.Created);
        EnsureUtc(utcNow);
        if (orderGuid == Guid.Empty || customerId <= 0 ||
            OriginalOrderGuid.HasValue || OriginalCustomerId.HasValue)
        {
            throw new InvalidOperationException("The original order identity must be bound exactly once.");
        }

        OriginalOrderGuid = orderGuid;
        OriginalCustomerId = customerId;
        Touch(utcNow);
    }

    /// <summary>Records durable intent before any outbound request; persist before contacting the provider.</summary>
    public void BeginInitiation(DateTime utcNow)
    {
        RequireStatus(PaymentAttemptStatus.Created);
        MoveTo(PaymentAttemptStatus.Initiating, utcNow);
    }

    /// <summary>Records an authority established by a trusted provider response.</summary>
    public void RecordAuthority(string authority, DateTime? expiresOnUtc, DateTime utcNow)
    {
        RequireStatus(PaymentAttemptStatus.Initiating, PaymentAttemptStatus.Unknown);
        EnsureUtc(utcNow);
        if (expiresOnUtc.HasValue)
        {
            EnsureUtc(expiresOnUtc.Value);
        }

        if (ConfirmationStartedOnUtc.HasValue)
        {
            throw new InvalidOperationException("The authority cannot be reopened after confirmation was claimed.");
        }

        var value = Required(authority, 256);
        if (Authority != null && !string.Equals(Authority, value, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The existing authority cannot be replaced.");
        }

        Authority = value;
        ExpiresOnUtc ??= expiresOnUtc;
        MoveTo(PaymentAttemptStatus.AwaitingPayment, utcNow);
    }

    /// <summary>Reserves the verification transition for an established authority.</summary>
    public void BeginVerification(DateTime utcNow)
        => BeginVerification(utcNow, null);

    internal void BeginVerification(DateTime utcNow, string candidateReferenceId)
    {
        RequireStatus(PaymentAttemptStatus.AwaitingPayment, PaymentAttemptStatus.Unknown);
        EnsureUtc(utcNow);
        if (Authority == null || !HoldsOrderReservation || ConfirmationStartedOnUtc.HasValue)
        {
            throw new InvalidOperationException("Confirmation requires an existing reserved authority and a new claim.");
        }

        ConfirmationCandidateReferenceId = candidateReferenceId == null ? null : Required(candidateReferenceId, 256);
        ConfirmationStartedOnUtc = utcNow;
        MoveTo(PaymentAttemptStatus.Verifying, utcNow);
    }

    /// <summary>Records a single server-side confirmation observation, without declaring payment success.</summary>
    public void RecordConfirmationObservation(int? responseStatus, string observedReferenceId,
        long? reportedAmount, bool? matchesRequest, DateTime utcNow)
    {
        RequireStatus(PaymentAttemptStatus.Verifying);
        EnsureUtc(utcNow);
        if (!ConfirmationStartedOnUtc.HasValue || ConfirmationObservedOnUtc.HasValue || !HoldsOrderReservation)
        {
            throw new InvalidOperationException("A committed unobserved confirmation claim is required.");
        }

        if (observedReferenceId != null)
        {
            Required(observedReferenceId, 256);
        }

        if (reportedAmount is <= 0 ||
            (matchesRequest == true && (observedReferenceId == null ||
                (reportedAmount.HasValue && reportedAmount.Value != GatewayAmount))) ||
            (matchesRequest == null && (responseStatus.HasValue || observedReferenceId != null || reportedAmount.HasValue)))
        {
            throw new ArgumentException("Inconsistent confirmation observation.");
        }

        ConfirmationObservedOnUtc = utcNow;
        ConfirmationResponseStatus = responseStatus;
        ConfirmationReferenceId = observedReferenceId;
        ConfirmationReportedAmount = reportedAmount;
        ConfirmationMatchesRequest = matchesRequest;
        MoveTo(PaymentAttemptStatus.Unknown, utcNow);
    }

    /// <summary>Preserves the reservation when a provider outcome cannot be established.</summary>
    public void MarkUnknown(DateTime utcNow)
    {
        RequireStatus(PaymentAttemptStatus.Initiating, PaymentAttemptStatus.AwaitingPayment,
            PaymentAttemptStatus.Verifying, PaymentAttemptStatus.Unknown);
        MoveTo(PaymentAttemptStatus.Unknown, utcNow);
    }

    /// <summary>Records authenticated bank evidence; raw callback values must never call this method.</summary>
    public void RecordVerifiedPayment(string authority, string referenceId, long verifiedGatewayAmount,
        PaymentAmountUnit verifiedGatewayAmountUnit, DateTime utcNow)
    {
        EnsureUtc(utcNow);
        if (Authority == null || !string.Equals(Authority, authority, StringComparison.Ordinal) ||
            verifiedGatewayAmount != GatewayAmount || verifiedGatewayAmountUnit != GatewayAmountUnit)
        {
            throw new InvalidOperationException("Provider identity or amount mismatch.");
        }

        var reference = Required(referenceId, 256);
        if (Status == PaymentAttemptStatus.Succeeded)
        {
            if (!string.Equals(ReferenceId, reference, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Conflicting provider reference.");
            }
            return;
        }

        RequireStatus(PaymentAttemptStatus.AwaitingPayment, PaymentAttemptStatus.Verifying,
            PaymentAttemptStatus.Unknown, PaymentAttemptStatus.Failed,
            PaymentAttemptStatus.Cancelled, PaymentAttemptStatus.Expired);
        ReferenceId = reference;
        VerifiedOnUtc = utcNow;
        if (!HoldsOrderReservation)
        {
            ApplicationStatus = PaymentApplicationStatus.RequiresReview;
        }

        MoveTo(PaymentAttemptStatus.Succeeded, utcNow);
    }

    /// <summary>Releases the reservation only after authoritative proof that payment cannot occur.</summary>
    public void RecordDefinitiveFailure(PaymentAttemptStatus terminalStatus, DateTime utcNow)
    {
        RequireStatus(PaymentAttemptStatus.Initiating, PaymentAttemptStatus.AwaitingPayment,
            PaymentAttemptStatus.Verifying, PaymentAttemptStatus.Unknown);
        if (terminalStatus is not (PaymentAttemptStatus.Failed or PaymentAttemptStatus.Cancelled or PaymentAttemptStatus.Expired))
        {
            throw new ArgumentOutOfRangeException(nameof(terminalStatus));
        }

        EnsureUtc(utcNow);
        HoldsOrderReservation = false;
        MoveTo(terminalStatus, utcNow);
    }

    /// <summary>Records native settlement; caller must coordinate it with the native order transaction.</summary>
    public void MarkApplied(DateTime utcNow)
    {
        RequireStatus(PaymentAttemptStatus.Succeeded);
        EnsureUtc(utcNow);
        if (ApplicationStatus == PaymentApplicationStatus.Applied)
        {
            return;
        }

        if (!HoldsOrderReservation || ApplicationStatus != PaymentApplicationStatus.NotApplied)
        {
            throw new InvalidOperationException("Payment requires manual reconciliation.");
        }

        ApplicationStatus = PaymentApplicationStatus.Applied;
        Touch(utcNow);
    }

    /// <summary>Flags a verified bank payment that cannot safely settle the order automatically.</summary>
    public void MarkRequiresReview(DateTime utcNow)
    {
        RequireStatus(PaymentAttemptStatus.Succeeded);
        EnsureUtc(utcNow);
        if (ApplicationStatus == PaymentApplicationStatus.Applied)
        {
            throw new InvalidOperationException("An applied payment cannot be unapplied.");
        }

        if (ApplicationStatus != PaymentApplicationStatus.RequiresReview)
        {
            ApplicationStatus = PaymentApplicationStatus.RequiresReview;
            Touch(utcNow);
        }
    }

    private void MoveTo(PaymentAttemptStatus status, DateTime utcNow)
    {
        EnsureUtc(utcNow);
        Status = status;
        Touch(utcNow);
    }

    private void Touch(DateTime utcNow)
    {
        UpdatedOnUtc = utcNow;
        Revision = Guid.NewGuid();
    }

    private void RequireStatus(params PaymentAttemptStatus[] allowed)
    {
        if (Array.IndexOf(allowed, Status) < 0)
        {
            throw new InvalidOperationException("Invalid payment transition.");
        }
    }

    private static void EnsureUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("UTC is required.");
        }
    }

    private static string Required(string value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength)
        {
            throw new ArgumentException("Invalid required payment field.");
        }
        return value;
    }
}
