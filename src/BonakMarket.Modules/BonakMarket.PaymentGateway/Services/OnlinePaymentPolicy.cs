using System;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.Behpardakht;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.PaymentGateway.Services;

internal static class OnlinePaymentPolicy
{
    internal static bool IsSupported(string systemName)
        => OnlineCheckoutPolicy.IsSupported(systemName);

    // Common wire-level guard. Provider-specific requirements are checked by each client.
    internal static bool IsValidGatewayAttempt(PaymentAttempt attempt, string providerSystemName, PaymentAttemptStatus status)
        => attempt.Id > 0 && attempt.ProviderSystemName == providerSystemName &&
            HasExactRialGatewayAmount(attempt) &&
            attempt.Status == status && attempt.HoldsOrderReservation;

    internal static bool HasExactRialGatewayAmount(PaymentAttempt attempt)
        => attempt.CurrencyCode == "IRR" && attempt.GatewayAmountUnit == PaymentAmountUnit.Rial &&
            attempt.GatewayAmount > 0 && attempt.GatewayAmount == attempt.Amount;

    internal static bool IsValidSnapshot(OnlinePaymentSnapshot snapshot)
        => snapshot != null && IsSupported(snapshot.ProviderSystemName) && snapshot.OrderId > 0 && snapshot.OrderGuid != Guid.Empty &&
            snapshot.CustomerId > 0 && snapshot.StoreId > 0 && snapshot.IdempotencyKey != Guid.Empty &&
            OnlineCheckoutPolicy.IsValidAmount(snapshot.Amount, snapshot.BaseCurrencyCode);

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

        string segment = PaymentGatewayCatalog.CallbackSegment(providerSystemName);

        // Preserve the native application path.
        return new Uri(storeBaseUri, "payments/callback/" + segment + "/" + paymentId.ToString("D"));
    }
}
