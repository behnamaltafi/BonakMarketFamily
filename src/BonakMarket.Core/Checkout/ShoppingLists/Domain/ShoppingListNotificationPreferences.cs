namespace BonakMarket.Core.Checkout.ShoppingLists;

/// <summary>Independent opt-in preferences for a private purchase plan.</summary>
public sealed record ShoppingListNotificationPreferences(bool BackInStock, bool PriceDrop, bool Discount);
