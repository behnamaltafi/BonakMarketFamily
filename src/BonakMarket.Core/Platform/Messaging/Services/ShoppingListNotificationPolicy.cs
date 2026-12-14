using BonakMarket.Core.Checkout.ShoppingLists;

namespace BonakMarket.Core.Messaging;

/// <summary>Independent global ceiling and store policy for saved-list in-app notifications.</summary>
public static class ShoppingListNotificationPolicy
{
    /// <summary>Returns the effective intersection of admin switches and explicit list opt-ins.</summary>
    public static ShoppingListNotificationPreferences Effective(CustomerNotificationSettings global,
        CustomerNotificationSettings store, ShoppingListNotificationPreferences requested)
    {
        bool enabled = global.Enabled && store.Enabled;
        return new(
            enabled && global.ListStockInApp && store.ListStockInApp && requested.BackInStock,
            enabled && global.ListPriceDropInApp && store.ListPriceDropInApp && requested.PriceDrop,
            enabled && global.ListDiscountInApp && store.ListDiscountInApp && requested.Discount);
    }

    /// <summary>Whether any of the three independent list events is enabled.</summary>
    public static bool Any(ShoppingListNotificationPreferences preferences) =>
        preferences.BackInStock || preferences.PriceDrop || preferences.Discount;
}
