#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>Native cart line amounts for the selected quantity and configuration, in the working currency.</summary>
public sealed record CartLinePricingDto(string CurrencyCode, decimal UnitPrice, decimal? RegularUnitPrice,
    decimal LineTotal, decimal DiscountAmount, bool TaxInclusive)
{
    /// <summary>Native discount for the complete line, not a per-unit discount.</summary>
    public decimal LineDiscountAmount => DiscountAmount;
}
