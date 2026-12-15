namespace BonakMarket.StorefrontApi.Models;

/// <summary>Indicative catalog unit price for the pricing quantity, in the working currency. Use quote for a selected configuration.</summary>
public sealed record PriceDto(int ProductId, string CurrencyCode, decimal FinalPrice, decimal? RegularPrice, decimal DiscountAmount)
{
    /// <summary>Final unit price; alias of FinalPrice for shared price components.</summary>
    public decimal UnitPrice => FinalPrice;
    /// <summary>Regular unit price, if supplied by native pricing.</summary>
    public decimal? RegularUnitPrice => RegularPrice;
    /// <summary>Native discount per unit; distinct from saving against a retail reference.</summary>
    public decimal UnitDiscountAmount => DiscountAmount;
    /// <summary>Number of units used to calculate the displayed unit price.</summary>
    public int PricingQuantity { get; init; } = 1;
    /// <summary>Native retail/MSRP per sellable unit, in the same currency and tax basis as FinalPrice.</summary>
    public decimal? RetailPrice { get; init; }
    public bool TaxInclusive { get; init; }
    /// <summary>Native saving relative to the regular price or retail price, not an applied discount rule.</summary>
    public decimal? SavingPercentage { get; init; }
    public decimal? SavingAmount { get; init; }
    public string SavingReference { get; init; }
    /// <summary>Native saving against regular price only; null for an MSRP-only comparison.</summary>
    public decimal? DiscountPercentage => SavingReference == "regular_price" ? SavingPercentage : null;
}
