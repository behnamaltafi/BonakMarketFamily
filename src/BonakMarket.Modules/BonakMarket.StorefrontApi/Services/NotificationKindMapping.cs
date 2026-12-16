using BonakMarket.Core.Messaging;

namespace BonakMarket.StorefrontApi.Services;

internal static class NotificationKindMapping
{
    internal static string Code(CustomerNotificationKind kind) => kind switch
    {
        CustomerNotificationKind.OrderPlaced => "order_placed",
        CustomerNotificationKind.PaymentConfirmed => "payment_confirmed",
        CustomerNotificationKind.OrderShipped => "order_shipped",
        CustomerNotificationKind.OrderDelivered => "order_delivered",
        CustomerNotificationKind.OrderCancelled => "order_cancelled",
        CustomerNotificationKind.BackInStock => "back_in_stock",
        CustomerNotificationKind.ShoppingListBackInStock => "shopping_list_back_in_stock",
        CustomerNotificationKind.ShoppingListPriceDrop => "shopping_list_price_drop",
        CustomerNotificationKind.ShoppingListDiscount => "shopping_list_discount",
        _ => "unknown"
    };
}
