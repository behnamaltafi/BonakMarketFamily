using Microsoft.Extensions.Configuration;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Checkout.Shipping;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Conservative customer policy; native operator cancellation rules remain unchanged.</summary>
internal static class OrderCancellationPolicy
{
    internal const string EnableKey = "StorefrontApi:EnableCustomerOrderCancellation";

    internal static bool IsEnabled(IConfiguration configuration) =>
        configuration?.GetValue(EnableKey, false) == true;

    internal static bool IsCandidate(Order order) =>
        order != null && !order.Deleted && order.CanCancelOrder() &&
        order.OrderGuid != Guid.Empty && order.OrderStatus == OrderStatus.Pending &&
        order.PaymentStatus == PaymentStatus.Pending && order.ShippingStatus == ShippingStatus.NotYetShipped &&
        order.PaymentMethodSystemName == OfflineCheckoutPolicy.CashOnDelivery &&
        order.OrderTotal > 0m && order.CreditBalance == 0m && order.RefundedAmount == 0m &&
        !order.PaidDateUtc.HasValue && !order.CompletedOn.HasValue && !order.RewardPointsWereAdded &&
        !order.PaymentReferenceHashCode.HasValue && !order.HasNewPaymentNotification &&
        string.IsNullOrWhiteSpace(order.AuthorizationTransactionId) &&
        string.IsNullOrWhiteSpace(order.AuthorizationTransactionCode) &&
        string.IsNullOrWhiteSpace(order.CaptureTransactionId) &&
        string.IsNullOrWhiteSpace(order.SubscriptionTransactionId);

    internal static bool MatchesPlacement(Order order, CheckoutPlacementEvidence evidence) =>
        order != null && evidence != null && evidence.OrderGuid == order.OrderGuid &&
        evidence.CustomerId == order.CustomerId && evidence.StoreId == order.StoreId &&
        evidence.PaymentMethodSystemName == OfflineCheckoutPolicy.CashOnDelivery &&
        evidence.PaymentMethodSystemName == order.PaymentMethodSystemName &&
        evidence.AcceptedTotal == order.OrderTotal;
}
