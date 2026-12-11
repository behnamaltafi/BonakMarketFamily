#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>Native quote amounts for the requested quantity and configuration in the working currency.</summary>
public sealed record ProductQuotePricingDto(string CurrencyCode, decimal UnitPrice, decimal? RegularUnitPrice,
    decimal LineTotal, decimal DiscountAmount, bool TaxInclusive)
{
    /// <summary>Native discount for the complete line, not a per-unit discount.</summary>
    public decimal LineDiscountAmount => DiscountAmount;
}
