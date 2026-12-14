namespace BonakMarket.Core.Messaging;

/// <summary>Stable persisted customer notification identifiers. Values must not be reassigned.</summary>
public enum CustomerNotificationKind
{
    /// <summary>A new order was recorded.</summary>
    OrderPlaced = 1,
    /// <summary>A positive-value order was recorded as paid.</summary>
    PaymentConfirmed = 2,
    /// <summary>The entire order was marked shipped.</summary>
    OrderShipped = 3,
    /// <summary>The entire order was marked delivered.</summary>
    OrderDelivered = 4,
    /// <summary>The order status was changed to cancelled.</summary>
    OrderCancelled = 5,
    /// <summary>A requested product was observed back in stock.</summary>
    BackInStock = 6,
    /// <summary>A saved selection became available for its requested quantity.</summary>
    ShoppingListBackInStock = 7,
    /// <summary>A comparable saved selection unit price decreased.</summary>
    ShoppingListPriceDrop = 8,
    /// <summary>A new effective item discount became applicable to a saved selection.</summary>
    ShoppingListDiscount = 9
}
