using BonakMarket.Data.Hooks;

namespace BonakMarket.Core.Checkout.ShoppingLists;

/// <summary>Last comparable observation of an opted-in saved selection, not an authoritative price or stock source.</summary>
[Hookable(false)]
public sealed class ShoppingListObservation : BaseEntity
{
    /// <summary>Owned saved selection; observations are removed with it.</summary>
    public int ShoppingListItemId { get; set; }
    /// <summary>Null until a supported availability observation is established.</summary>
    public bool? Available { get; set; }
    /// <summary>Comparable native final unit price, or null when not eligible or known.</summary>
    public decimal? UnitPrice { get; set; }
    /// <summary>Whether an effective native item discount was observed; null when unknown.</summary>
    public bool? Discounted { get; set; }
    /// <summary>Fingerprint of the comparison basis, including currency, tax and selection context.</summary>
    public string PriceBasis { get; set; }
    /// <summary>Admin policy epoch at the last observation; changed epochs establish silent baselines.</summary>
    public string PolicyRevision { get; set; }
    /// <summary>Earliest UTC time to evaluate this selection again.</summary>
    public DateTime NextCheckUtc { get; set; }
    /// <summary>Application-generated optimistic concurrency token for atomic observation updates.</summary>
    public Guid Revision { get; set; } = Guid.NewGuid();
}
