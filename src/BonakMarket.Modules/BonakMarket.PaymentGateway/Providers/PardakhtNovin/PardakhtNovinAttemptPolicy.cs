using System;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

internal static class PardakhtNovinAttemptPolicy
{
    internal static bool IsValidSnapshot(PardakhtNovinOrderSnapshot snapshot)
        => snapshot != null && snapshot.OrderId > 0 && snapshot.OrderGuid != Guid.Empty &&
            snapshot.CustomerId > 0 && snapshot.StoreId > 0 && snapshot.IdempotencyKey != Guid.Empty &&
            snapshot.BaseCurrencyCode == "IRR" && snapshot.Amount > 0 &&
            snapshot.Amount == decimal.Truncate(snapshot.Amount) && snapshot.Amount <= long.MaxValue;

    internal static bool IsPayable(Order order, PardakhtNovinOrderSnapshot snapshot)
        => IsValidSnapshot(snapshot) && order != null && !order.Deleted &&
            order.Id == snapshot.OrderId && order.OrderGuid == snapshot.OrderGuid &&
            order.CustomerId == snapshot.CustomerId && order.StoreId == snapshot.StoreId &&
            order.PaymentMethodSystemName == PardakhtNovinProvider.SystemName &&
            order.OrderStatus == OrderStatus.Pending && order.PaymentStatus == PaymentStatus.Pending &&
            order.PaidDateUtc == null && order.RefundedAmount == 0 &&
            string.IsNullOrEmpty(order.AuthorizationTransactionId) &&
            string.IsNullOrEmpty(order.CaptureTransactionId) &&
            string.IsNullOrEmpty(order.AuthorizationTransactionCode) &&
            string.IsNullOrEmpty(order.SubscriptionTransactionId) && order.PaymentReferenceHashCode == null &&
            order.OrderTotal == snapshot.Amount;

    internal static bool MatchesAttempt(PaymentAttempt attempt, PardakhtNovinOrderSnapshot snapshot)
        => IsValidSnapshot(snapshot) && attempt != null && attempt.OrderId == snapshot.OrderId &&
            attempt.OriginalOrderGuid == snapshot.OrderGuid && attempt.OriginalCustomerId == snapshot.CustomerId &&
            attempt.StoreId == snapshot.StoreId && attempt.ProviderSystemName == PardakhtNovinProvider.SystemName &&
            attempt.IdempotencyKey == snapshot.IdempotencyKey && attempt.Amount == snapshot.Amount &&
            attempt.CurrencyCode == snapshot.BaseCurrencyCode && attempt.GatewayAmountUnit == PaymentAmountUnit.Rial;

    internal static Uri BuildCallbackUrl(Uri storeBaseUri, Guid paymentId)
    {
        if (storeBaseUri == null || !storeBaseUri.IsAbsoluteUri ||
            storeBaseUri.Scheme != Uri.UriSchemeHttps || storeBaseUri.IsLoopback ||
            storeBaseUri.HostNameType != UriHostNameType.Dns || !string.IsNullOrEmpty(storeBaseUri.UserInfo) ||
            !string.IsNullOrEmpty(storeBaseUri.Query) || !string.IsNullOrEmpty(storeBaseUri.Fragment) ||
            !storeBaseUri.AbsolutePath.EndsWith("/", StringComparison.Ordinal) || paymentId == Guid.Empty)
        {
            throw new InvalidOperationException("A trusted HTTPS store origin and payment identifier are required.");
        }

        // Relative route preserves the native store's application path base.
        // The callback controller is added in a later phase; no live caller is wired now.
        return new Uri(storeBaseUri, "payments/callback/pardakhtnovin/" + paymentId.ToString("D"));
    }
}
