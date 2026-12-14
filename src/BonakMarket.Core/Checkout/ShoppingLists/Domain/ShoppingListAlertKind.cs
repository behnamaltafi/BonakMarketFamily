namespace BonakMarket.Core.Checkout.ShoppingLists;

/// <summary>Transitions of an observed saved selection, independent of delivery.</summary>
public enum ShoppingListAlertKind
{
    /// <summary>The selection became available.</summary>
    BackInStock = 1,
    /// <summary>The comparable final unit price decreased.</summary>
    PriceDrop = 2,
    /// <summary>A new effective item discount became applicable.</summary>
    Discount = 3
}
