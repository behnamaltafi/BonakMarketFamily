namespace BonakMarket.Core.Catalog.Products;

/// <summary>Outcome of the explicit stock channel selection operation.</summary>
public enum StockChannelSelectionStatus
{
    /// <summary>Subscription created, replaced, or already selected.</summary>
    Success,
    /// <summary>The selected channel is unavailable in this deployment or store.</summary>
    Unavailable,
    /// <summary>The product or customer/store scope cannot be accessed.</summary>
    NotFound,
    /// <summary>The product does not satisfy native subscription rules.</summary>
    NotEligible,
    /// <summary>The native maximum subscription count is reached.</summary>
    LimitReached,
    /// <summary>Competing or ambiguous subscription state; reload before retry.</summary>
    Conflict,
    /// <summary>A usable customer email is required for email delivery.</summary>
    EmailRequired,
    /// <summary>A verified customer phone is required for SMS delivery.</summary>
    VerifiedPhoneRequired
}
