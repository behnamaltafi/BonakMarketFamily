using System;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.PaymentGateway.Domain;

using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.PaymentGateway.Services;

internal static class OnlinePaymentPolicy
{
    internal static bool IsSupported(string systemName)
        => systemName is PardakhtNovinProvider.SystemName or ZarinpalProvider.SystemName or BehpardakhtProvider.SystemName;

    internal static bool IsValidSnapshot(OnlinePaymentSnapshot snapshot)
        => snapshot != null && IsSupported(snapshot.ProviderSystemName) && snapshot.OrderId > 0 && snapshot.OrderGuid != Guid.Empty &&
            snapshot.CustomerId > 0 && snapshot.StoreId > 0 && snapshot.IdempotencyKey != Guid.Empty &&
            snapshot.BaseCurrencyCode == "IRR" && snapshot.Amount > 0 &&
            snapshot.Amount == decimal.Truncate(snapshot.Amount) && snapshot.Amount <= long.MaxValue;

    internal static bool IsPayable(Order order, OnlinePaymentSnapshot snapshot)
        => IsValidSnapshot(snapshot) && order != null && !order.Deleted &&
            order.Id == snapshot.OrderId && order.OrderGuid == snapshot.OrderGuid &&
            order.CustomerId == snapshot.CustomerId && order.StoreId == snapshot.StoreId &&
            order.PaymentMethodSystemName == snapshot.ProviderSystemName &&
            order.OrderStatus == OrderStatus.Pending && order.PaymentStatus == PaymentStatus.Pending &&
            order.PaidDateUtc == null && order.RefundedAmount == 0 &&
            string.IsNullOrEmpty(order.AuthorizationTransactionId) &&
            string.IsNullOrEmpty(order.CaptureTransactionId) &&
            string.IsNullOrEmpty(order.AuthorizationTransactionCode) &&
            string.IsNullOrEmpty(order.SubscriptionTransactionId) && order.PaymentReferenceHashCode == null &&
            order.OrderTotal == snapshot.Amount;

    internal static bool MatchesAttempt(PaymentAttempt attempt, OnlinePaymentSnapshot snapshot)
        => IsValidSnapshot(snapshot) && attempt != null && attempt.OrderId == snapshot.OrderId &&
            attempt.OriginalOrderGuid == snapshot.OrderGuid && attempt.OriginalCustomerId == snapshot.CustomerId &&
            attempt.StoreId == snapshot.StoreId && attempt.ProviderSystemName == snapshot.ProviderSystemName &&
            attempt.IdempotencyKey == snapshot.IdempotencyKey && attempt.Amount == snapshot.Amount &&
            attempt.CurrencyCode == snapshot.BaseCurrencyCode && attempt.GatewayAmountUnit == PaymentAmountUnit.Rial;

    internal static Uri BuildCallbackUrl(Uri storeBaseUri, Guid paymentId, string providerSystemName)
    {
        if (storeBaseUri == null || !storeBaseUri.IsAbsoluteUri ||
            storeBaseUri.Scheme != Uri.UriSchemeHttps || storeBaseUri.IsLoopback ||
            storeBaseUri.HostNameType != UriHostNameType.Dns || !string.IsNullOrEmpty(storeBaseUri.UserInfo) ||
            !string.IsNullOrEmpty(storeBaseUri.Query) || !string.IsNullOrEmpty(storeBaseUri.Fragment) ||
            !storeBaseUri.AbsolutePath.EndsWith("/", StringComparison.Ordinal) || paymentId == Guid.Empty)
        {
            throw new InvalidOperationException("A trusted HTTPS store origin and payment identifier are required.");
        }

        string segment = providerSystemName switch
        {
            PardakhtNovinProvider.SystemName => "pardakhtnovin",
            ZarinpalProvider.SystemName => "zarinpal",
            BehpardakhtProvider.SystemName => "behpardakht",
            _ => throw new ArgumentException("Unsupported payment provider.", nameof(providerSystemName))
        };

        // Preserve the native application path. No public callback is wired yet.
        return new Uri(storeBaseUri, "payments/callback/" + segment + "/" + paymentId.ToString("D"));
    }
}
