using BonakMarket.Core.Checkout.Orders;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

internal static class PardakhtNovinSettlementPolicy
{
    internal static bool HasVerifiedEvidence(PaymentAttempt attempt)
        => attempt?.ProviderSystemName == PardakhtNovinProvider.SystemName &&
            OnlinePaymentSettlementPolicy.HasVerifiedEvidence(attempt);

    internal static bool CanApply(PaymentAttempt attempt, Order order, string currentBaseCurrencyCode)
        => attempt?.ProviderSystemName == PardakhtNovinProvider.SystemName &&
            OnlinePaymentSettlementPolicy.CanApply(attempt, order, currentBaseCurrencyCode);
}
