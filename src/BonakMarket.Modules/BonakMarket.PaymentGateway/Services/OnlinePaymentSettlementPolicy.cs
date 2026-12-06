using System;
using System.Linq;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Final native application checks for independently verified payment evidence.</summary>
internal static class OnlinePaymentSettlementPolicy
{
    internal static bool HasVerifiedEvidence(PaymentAttempt attempt)
    {
        if (attempt == null || attempt.Status != PaymentAttemptStatus.Succeeded ||
            !attempt.VerifiedOnUtc.HasValue || string.IsNullOrWhiteSpace(attempt.ReferenceId) ||
            attempt.ReferenceId.Length > 256 || attempt.CurrencyCode != "IRR" ||
            attempt.Amount <= 0 || attempt.GatewayAmount != attempt.Amount ||
            attempt.GatewayAmountUnit != PaymentAmountUnit.Rial)
        {
            return false;
        }

        return attempt.ProviderSystemName switch
        {
            PardakhtNovinProvider.SystemName => PardakhtNovinClient.IsSafeToken(attempt.Authority),
            ZarinpalProvider.SystemName => ZarinpalClient.IsSafeAuthority(attempt.Authority) &&
                IsPositiveNumeric(attempt.ReferenceId),
            BehpardakhtProvider.SystemName => BehpardakhtClient.IsSafeRefId(attempt.Authority) &&
                IsPositiveNumeric(attempt.ReferenceId) &&
                string.Equals(attempt.ConfirmationCandidateReferenceId, attempt.ReferenceId, StringComparison.Ordinal),
            _ => false
        };
    }

    private static bool IsPositiveNumeric(string value)
        => value.All(char.IsAsciiDigit) && value.Any(c => c != '0');

    internal static bool CanApply(PaymentAttempt attempt, Order order, string currentBaseCurrencyCode)
    {
        if (!HasVerifiedEvidence(attempt) || !attempt.HoldsOrderReservation ||
            attempt.ApplicationStatus != PaymentApplicationStatus.NotApplied ||
            !attempt.OriginalOrderGuid.HasValue || !attempt.OriginalCustomerId.HasValue ||
            currentBaseCurrencyCode != attempt.CurrencyCode)
        {
            return false;
        }

        var snapshot = new OnlinePaymentSnapshot(attempt.OrderId, attempt.OriginalOrderGuid.Value,
            attempt.OriginalCustomerId.Value, attempt.StoreId, attempt.Amount,
            attempt.CurrencyCode, attempt.IdempotencyKey, attempt.ProviderSystemName);
        return OnlinePaymentPolicy.IsPayable(order, snapshot);
    }
}
