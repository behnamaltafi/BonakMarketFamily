using System;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

internal static class PardakhtNovinSettlementPolicy
{
    internal static bool HasVerifiedEvidence(PaymentAttempt attempt)
        => attempt != null && attempt.ProviderSystemName == PardakhtNovinProvider.SystemName &&
            attempt.Status == PaymentAttemptStatus.Succeeded && attempt.VerifiedOnUtc.HasValue &&
            PardakhtNovinClient.IsSafeToken(attempt.Authority) &&
            !string.IsNullOrWhiteSpace(attempt.ReferenceId) && attempt.ReferenceId.Length <= 256 &&
            attempt.CurrencyCode == "IRR" && attempt.Amount > 0 &&
            attempt.GatewayAmount == attempt.Amount && attempt.GatewayAmountUnit == PaymentAmountUnit.Rial;

    internal static bool CanApply(PaymentAttempt attempt, Order order, string currentBaseCurrencyCode)
    {
        if (!HasVerifiedEvidence(attempt) || !attempt.HoldsOrderReservation ||
            attempt.ApplicationStatus != PaymentApplicationStatus.NotApplied ||
            !attempt.OriginalOrderGuid.HasValue || !attempt.OriginalCustomerId.HasValue ||
            currentBaseCurrencyCode != attempt.CurrencyCode)
        {
            return false;
        }

        // Reuse the same native payable order checks as the initiation path.
        var snapshot = new PardakhtNovinOrderSnapshot(attempt.OrderId, attempt.OriginalOrderGuid.Value,
            attempt.OriginalCustomerId.Value, attempt.StoreId, attempt.Amount,
            attempt.CurrencyCode, attempt.IdempotencyKey);
        return PardakhtNovinAttemptPolicy.IsPayable(order, snapshot);
    }
}
