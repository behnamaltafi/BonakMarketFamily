using System;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>Internal outcome. No merchant credential, bank response body or database identity is returned.</summary>
internal sealed class PardakhtNovinStartResult(PardakhtNovinStartOutcome outcome, Guid? paymentId = null,
    PaymentAttemptStatus? status = null, Uri redirectUrl = null)
{
    public PardakhtNovinStartOutcome Outcome { get; } = outcome;
    public Guid? PaymentId { get; } = paymentId;
    public PaymentAttemptStatus? Status { get; } = status;
    public Uri RedirectUrl { get; } = redirectUrl;
}
