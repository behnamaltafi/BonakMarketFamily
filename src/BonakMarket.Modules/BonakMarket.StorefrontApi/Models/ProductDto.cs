#nullable enable
namespace BonakMarket.StorefrontApi.Models;

public class ProductDto
{
    public int Id { get; set; }
    /// <summary>Same product identifier as Id, matching cart and order lines.</summary>
    public int ProductId => Id;
    public string Name { get; set; } = string.Empty;
    public string? ShortDescription { get; set; }
    public string? Sku { get; set; }
    public int? MediaFileId { get; set; }
    public string? ImageUrl { get; set; }
    /// <summary>Small image of the selected product media, or null when no actual image exists.</summary>
    public string? ThumbnailUrl { get; set; }
    /// <summary>Product-detail sized image of the selected product media.</summary>
    public string? LargeImageUrl { get; set; }
    /// <summary>Stored source image, which may have been resized on upload.</summary>
    public string? OriginalImageUrl { get; set; }
    public PriceDto? Price { get; set; }
    // Availability describes sellability, not an inventory reservation.
    public string Availability { get; set; } = "unavailable";
    public int MinimumQuantity { get; set; }
    public int MaximumQuantity { get; set; }
    public int QuantityStep { get; set; }
    public IReadOnlyList<int> AllowedQuantities { get; set; } = [];
    public QuantityUnitDto? QuantityUnit { get; set; }
    public int? UnitsPerPackage { get; set; }
    /// <summary>Derived retail price per individual item, only for an explicitly configured package sale unit.</summary>
    public decimal? ConsumerPrice { get; set; }
    public string? ConsumerPriceCurrencyCode { get; set; }
    public bool RequiresConfiguration { get; set; }
    public bool CanAddToCart { get; set; }
    public bool? HasDiscount { get; set; }
    public bool IsPreOrder { get; set; }
    /// <summary>Whether a quantity-based tier (quantity greater than one) is configured for the current store and customer; null without price permission.</summary>
    public bool? HasTierPrice { get; set; }
    /// <summary>Featured in at least one visible native category or brand mapping.</summary>
    public bool IsFeatured { get; set; }
    /// <summary>Indicative gross resale margin relative to the native retail price for the same sale unit.</summary>
    public decimal? ProfitMarginPercentage { get; set; }
    public int ReviewCount { get; set; }
    public decimal? AverageRating { get; set; }
}
