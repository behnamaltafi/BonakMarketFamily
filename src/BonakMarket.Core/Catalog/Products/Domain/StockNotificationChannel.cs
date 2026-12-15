namespace BonakMarket.Core.Catalog.Products;

/// <summary>Persisted channel selection for one native stock subscription.</summary>
public enum StockNotificationChannel
{
    /// <summary>Legacy native email notification.</summary>
    Email = 1,

    /// <summary>Private in-app product notification.</summary>
    InApp = 2,

    /// <summary>Explicit verified-phone SMS subscription.</summary>
    Sms = 3
}
