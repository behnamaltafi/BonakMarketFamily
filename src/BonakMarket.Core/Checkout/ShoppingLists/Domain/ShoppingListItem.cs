namespace BonakMarket.Core.Checkout.ShoppingLists;

/// <summary>One product selection in a purchase plan; never a stock reservation or price snapshot.</summary>
public sealed class ShoppingListItem : BaseEntity
{
    /// <summary>Parent list identifier.</summary>
    public int ShoppingListId { get; set; }
    /// <summary>Native product identifier; retained if the product is removed.</summary>
    public int ProductId { get; set; }
    /// <summary>Requested quantity of the native sale unit.</summary>
    public int Quantity { get; set; }
    /// <summary>Canonical JSON array of selected variant attribute/value identifiers.</summary>
    public string VariantSelection { get; set; }
    /// <summary>Canonical selection fingerprint for uniqueness.</summary>
    public string SelectionKey { get; set; }
    /// <summary>Creation time in UTC.</summary>
    public DateTime CreatedOnUtc { get; set; }
    /// <summary>Last modification time in UTC.</summary>
    public DateTime UpdatedOnUtc { get; set; }
}
