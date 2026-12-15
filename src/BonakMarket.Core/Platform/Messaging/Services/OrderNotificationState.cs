using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Checkout.Shipping;

namespace BonakMarket.Core.Messaging;

internal sealed record OrderNotificationState(int OrderStatusId, int PaymentStatusId, int ShippingStatusId,
    DateTime? PaidDateUtc, decimal OrderTotal)
{
    internal bool IsPending => OrderStatusId == (int)OrderStatus.Pending;
    internal bool IsCancelled => OrderStatusId == (int)OrderStatus.Cancelled;
    internal bool IsPaid => PaymentStatusId == (int)PaymentStatus.Paid && PaidDateUtc.HasValue;
    internal bool IsShipped => ShippingStatusId == (int)ShippingStatus.Shipped;
    internal bool IsDelivered => ShippingStatusId == (int)ShippingStatus.Delivered;

    internal static OrderNotificationState From(Order order) => new(order.OrderStatusId,
        order.PaymentStatusId, order.ShippingStatusId, order.PaidDateUtc, order.OrderTotal);
}
