namespace BonakMarket.Core.Checkout.ShoppingLists;

/// <summary>A private, persistent purchase plan for one customer and store.</summary>
public sealed class ShoppingList : BaseEntity
{
    /// <summary>Owning customer identifier.</summary>
    public int CustomerId { get; set; }
    /// <summary>Owning store identifier.</summary>
    public int StoreId { get; set; }
    /// <summary>Customer-visible name.</summary>
    public string Name { get; set; }
    /// <summary>Canonical name fingerprint for uniqueness.</summary>
    public string NameKey { get; set; }
    /// <summary>Opt in to availability alerts for saved selections.</summary>
    public bool NotifyBackInStock { get; set; }
    /// <summary>Opt in to price-decrease alerts for saved selections.</summary>
    public bool NotifyPriceDrop { get; set; }
    /// <summary>Opt in to new-discount alerts for saved selections.</summary>
    public bool NotifyDiscount { get; set; }
    /// <summary>Creation time in UTC.</summary>
    public DateTime CreatedOnUtc { get; set; }
    /// <summary>Last modification time in UTC.</summary>
    public DateTime UpdatedOnUtc { get; set; }
}
