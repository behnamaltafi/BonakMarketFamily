using System;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

internal static class PardakhtNovinAttemptPolicy
{
    internal static bool IsValidSnapshot(PardakhtNovinOrderSnapshot snapshot)
        => OnlinePaymentPolicy.IsValidSnapshot(snapshot?.ToOnline());

    internal static bool IsPayable(Order order, PardakhtNovinOrderSnapshot snapshot)
        => OnlinePaymentPolicy.IsPayable(order, snapshot?.ToOnline());

    internal static bool MatchesAttempt(PaymentAttempt attempt, PardakhtNovinOrderSnapshot snapshot)
        => OnlinePaymentPolicy.MatchesAttempt(attempt, snapshot?.ToOnline());

    internal static Uri BuildCallbackUrl(Uri storeBaseUri, Guid paymentId)
        => OnlinePaymentPolicy.BuildCallbackUrl(storeBaseUri, paymentId, PardakhtNovinProvider.SystemName);
}
