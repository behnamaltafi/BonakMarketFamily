using System;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Internal lifecycle result. Handoff is returned only after committed authority.</summary>
internal sealed record OnlinePaymentStartResult(OnlinePaymentStartOutcome Outcome, Guid? PaymentId = null,
    PaymentAttemptStatus? Status = null, OnlinePaymentHandoff Handoff = null);
