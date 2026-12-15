using BonakMarket.Core.Catalog.Products;

namespace BonakMarket.Core.Messaging;

/// <summary>Administrator ceiling for explicit stock subscriptions. Legacy email is managed separately.</summary>
public static class StockNotificationPolicy
{
    /// <summary>New channels require both the global and effective store switches.</summary>
    public static bool Allows(CustomerNotificationSettings global, CustomerNotificationSettings store,
        StockNotificationChannel channel)
        => global.Enabled && store.Enabled && (channel switch
        {
            StockNotificationChannel.InApp => global.StockInApp && store.StockInApp,
            StockNotificationChannel.Sms => global.StockSms && store.StockSms,
            _ => false
        });
}
