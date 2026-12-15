namespace BonakMarket.StorefrontApi.Models;

public sealed record OrderLineDto(int Id, int ProductId, int Quantity, decimal? UnitPriceInclTax, decimal? PriceInclTax)
{
    public string Sku { get; init; }
    public string CurrentProductName { get; init; }
    public string CurrentImageUrl { get; init; }
    /// <summary>Current visible product metadata, not a historical snapshot.</summary>
    public string Name => CurrentProductName;
    public string ImageUrl => CurrentImageUrl;
    public int? MediaFileId { get; init; }
    public string ThumbnailUrl { get; init; }
    public string LargeImageUrl { get; init; }
    public string OriginalImageUrl { get; init; }
    public string AttributeDescriptionHtml { get; init; }
    public decimal? UnitPriceExclTax { get; init; }
    public decimal? PriceExclTax { get; init; }
    public decimal? DiscountAmountInclTax { get; init; }
    public decimal? DiscountAmountExclTax { get; init; }
    public decimal TaxRate { get; init; }
    public string CurrencyCode { get; init; }
}
