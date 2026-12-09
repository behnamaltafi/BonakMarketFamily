using System.ComponentModel.DataAnnotations;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.StorefrontApi.Models;

#nullable enable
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
public sealed record QuantityUnitDto(int Id, string Name, string? NamePlural);
/// <summary>Search-as-you-type inputs. Empty or too-short terms return no suggestions.</summary>
public sealed class InstantSearchRequest
{
    [StringLength(StorefrontLimits.MaxSearchLength)] public string? Search { get; set; }
    [Range(1, StorefrontLimits.MaxSuggestions)] public int? Limit { get; set; }
}

public sealed record InstantSearchProductDto(int Id, string Name, string? Sku, int? MediaFileId, string? ImageUrl);

public sealed record InstantSearchDto(string Search, bool Enabled, int MinimumTermLength, int Limit,
    bool HasMore, IReadOnlyList<InstantSearchProductDto> Items)
{
    /// <summary>Matching visible categories, limited independently from products.</summary>
    public IReadOnlyList<CategoryDto> Categories { get; init; } = [];
    /// <summary>Matching visible brands, limited independently from products.</summary>
    public IReadOnlyList<BrandDto> Brands { get; init; } = [];
    public bool HasMoreCategories { get; init; }
    public bool HasMoreBrands { get; init; }
}
public sealed class CategoryDto
{
    public int Id { get; set; }
    public int? ParentId { get; set; }
    public int DisplayOrder { get; set; }
    public string Name { get; set; } = string.Empty;
    public int? MediaFileId { get; set; }
    public string? ImageUrl { get; set; }
    public bool HasChildren { get; set; }
    public bool ShowOnHomePage { get; set; }
}
public sealed class BrandDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public int? MediaFileId { get; set; }
    public string? ImageUrl { get; set; }
}
#nullable restore
public sealed class OrderDto
{
    public int Id { get; set; }
    public string OrderNumber { get; set; }
    public DateTime CreatedOnUtc { get; set; }
    /// <summary>Historical total in CustomerCurrencyCode; null if historical currency metadata is invalid.</summary>
    public decimal? OrderTotal { get; set; }
    public int OrderStatusId { get; set; }
    public int PaymentStatusId { get; set; }
    public int ShippingStatusId { get; set; }
    public string CustomerCurrencyCode { get; set; }
    public decimal CurrencyRate { get; set; }
    /// <summary>Historical amount denomination, not the current working currency.</summary>
    public string CurrencyCode => OrderTotal.HasValue ? CustomerCurrencyCode : null;
    public int ItemCount { get; set; }
    public int TotalQuantity { get; set; }
    public DateTime? PaidDateUtc { get; set; }
    private OrderStatusDto _orderStatus, _paymentStatus, _shippingStatus;
    public OrderStatusDto OrderStatus => _orderStatus ?? OrderStatusMapping.Order(OrderStatusId);
    public OrderStatusDto PaymentStatus => _paymentStatus ?? OrderStatusMapping.Payment(PaymentStatusId);
    public OrderStatusDto ShippingStatus => _shippingStatus ?? OrderStatusMapping.Shipping(ShippingStatusId);
    internal void LocalizeStatuses(BonakMarket.Core.Localization.ILocalizationService localization)
    {
        _orderStatus = OrderStatusMapping.Order(OrderStatusId, localization);
        _paymentStatus = OrderStatusMapping.Payment(PaymentStatusId, localization);
        _shippingStatus = OrderStatusMapping.Shipping(ShippingStatusId, localization);
    }
    public DateTime? ScheduledDeliveryStartUtc { get; set; }
    public DateTime? ScheduledDeliveryEndUtc { get; set; }
    public string ScheduledDeliveryTimeZoneId { get; set; }
    public IReadOnlyList<OrderProductPreviewDto> PreviewProducts { get; set; } = [];
}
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
public sealed record OrderDetailDto(OrderDto Order, List<OrderLineDto> Items)
{
    public OrderFinancialsDto Financials { get; init; }
    public OrderAddressDto BillingAddress { get; init; }
    public OrderAddressDto ShippingAddress { get; init; }
    public string ShippingMethod { get; init; }
    public DateTimeOffset? ScheduledDeliveryStartUtc { get; init; }
    public DateTimeOffset? ScheduledDeliveryEndUtc { get; init; }
    public string ScheduledDeliveryTimeZoneId { get; init; }
    public string PaymentMethodSystemName { get; init; }
    public string CustomerComment { get; init; }
    public IReadOnlyList<ShipmentDto> Shipments { get; init; } = [];
    public OrderActionsDto AllowedActions { get; init; }
    public string BrowserInvoiceUrl { get; init; }
    public string BrowserPaymentUrl { get; init; }
}
public sealed class CouponRequest
{
    [Required, StringLength(200)] public string Code { get; set; }
}
/// <summary>Legacy compact estimate in working currency. Use the full cart summary for checkout decisions.</summary>
public sealed record CartTotalDto(decimal? Total, decimal DiscountAmount, string CurrencyCode);
public sealed record CartItemDto(int Id, int ProductId, int Quantity, bool Active, int? ParentItemId);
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
public sealed class AddCartItem
{
    [Range(1, int.MaxValue)] public int ProductId { get; set; }
    [Range(1, StorefrontLimits.MaxQuantity)] public int Quantity { get; set; } = 1;
    [MaxLength(StorefrontLimits.MaxVariantChoices)] public List<VariantChoice> Variants { get; set; } = new();
}
public sealed class UpdateCartItem : IValidatableObject
{
    [Range(1, StorefrontLimits.MaxQuantity)] public int? Quantity { get; set; }
    public bool? Active { get; set; }
    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (!Quantity.HasValue && !Active.HasValue)
            yield return new ValidationResult("Quantity or active is required.", new[] { nameof(Quantity), nameof(Active) });
    }
}

#nullable enable
public record PageDto<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount, int TotalPages)
{
    public bool HasNextPage => Page < TotalPages;
    public bool HasPreviousPage => Page > 1;
}
public class PageRequest
{
    [Range(1, StorefrontLimits.MaxPage)] public int Page { get; set; } = StorefrontLimits.DefaultPage;
    [Range(1, StorefrontLimits.MaxPageSize)] public int PageSize { get; set; } = StorefrontLimits.DefaultPageSize;
}
public enum CatalogSort { Initial, NameAsc, NameDesc, PriceAsc, PriceDesc, Newest, BestSellers, DiscountDesc, ProfitMarginDesc }
public class ProductFilterRequest : SearchPageRequest, IValidatableObject
{
    /// <summary>Category IDs, matched using OR.</summary>
    [MaxLength(StorefrontLimits.MaxCatalogFilterIds)] public int[]? CategoryIds { get; set; }
    /// <summary>Brand IDs, matched using OR.</summary>
    [MaxLength(StorefrontLimits.MaxCatalogFilterIds)] public int[]? BrandIds { get; set; }
    /// <summary>Filter on configured quantity-based tiers available to the current store and customer.</summary>
    public bool? HasTierPrice { get; set; }
    /// <summary>Minimum catalog price in the current working currency.</summary>
    public decimal? MinPrice { get; set; }
    /// <summary>Maximum catalog price in the current working currency.</summary>
    public decimal? MaxPrice { get; set; }
    public bool? InStock { get; set; }
    public bool? HasDiscount { get; set; }
    public bool? ShowOnHomePage { get; set; }
    /// <summary>Filter products featured in a visible category or brand mapping.</summary>
    public bool? IsFeatured { get; set; }
    /// <summary>Filterable specification option IDs; OR within an attribute and AND across attributes.</summary>
    [MaxLength(StorefrontLimits.MaxCatalogFilterIds)] public int[]? SpecificationOptionIds { get; set; }
    public bool IncludePrice { get; set; } = true;
    internal bool RequiresPriceAccess => MinPrice.HasValue || MaxPrice.HasValue || HasDiscount.HasValue || HasTierPrice.HasValue;
    internal int[] SelectedCategoryIds => NormalizeIds(CategoryIds);
    internal int[] SelectedBrandIds => NormalizeIds(BrandIds);
    internal int[] SelectedSpecificationOptionIds => NormalizeIds(SpecificationOptionIds);

    private static int[] NormalizeIds(int[]? ids) =>
        (ids ?? []).Distinct().OrderBy(x => x).ToArray();
    public virtual IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if ((CategoryIds?.Length ?? 0) > StorefrontLimits.MaxCatalogFilterIds || CategoryIds?.Any(x => x <= 0) == true)
            yield return new ValidationResult("Invalid category IDs.", new[] { nameof(CategoryIds) });
        if ((BrandIds?.Length ?? 0) > StorefrontLimits.MaxCatalogFilterIds || BrandIds?.Any(x => x <= 0) == true)
            yield return new ValidationResult("Invalid brand IDs.", new[] { nameof(BrandIds) });
        if ((SpecificationOptionIds?.Length ?? 0) > StorefrontLimits.MaxCatalogFilterIds || SpecificationOptionIds?.Any(x => x <= 0) == true)
            yield return new ValidationResult("Invalid specification option IDs.", new[] { nameof(SpecificationOptionIds) });
        if (MinPrice < 0 || MaxPrice < 0 || MinPrice > MaxPrice)
            yield return new ValidationResult("Invalid price range.", new[] { nameof(MinPrice), nameof(MaxPrice) });
    }
}
public sealed class ProductSearchRequest : ProductFilterRequest
{
    public CatalogSort Sort { get; set; }
    internal bool RequiresPriceSortAccess => RequiresPriceAccess || Sort is CatalogSort.PriceAsc or CatalogSort.PriceDesc or CatalogSort.DiscountDesc or CatalogSort.ProfitMarginDesc;
    public override IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        foreach (var error in base.Validate(context)) yield return error;
        if (!Enum.IsDefined(Sort)) yield return new ValidationResult("Invalid sort.", new[] { nameof(Sort) });
    }
}
/// <summary>Product filters only; facets do not depend on pagination, sorting or price projection.</summary>
public sealed class ProductFacetsRequest : IValidatableObject
{
    [StringLength(StorefrontLimits.MaxSearchLength)] public string? Search { get; set; }
    /// <summary>Category IDs, matched using OR.</summary>
    [MaxLength(StorefrontLimits.MaxCatalogFilterIds)] public int[]? CategoryIds { get; set; }
    /// <summary>Brand IDs, matched using OR.</summary>
    [MaxLength(StorefrontLimits.MaxCatalogFilterIds)] public int[]? BrandIds { get; set; }
    /// <summary>Filter on configured quantity-based tiers available to the current store and customer.</summary>
    public bool? HasTierPrice { get; set; }
    /// <summary>Minimum catalog price in the current working currency.</summary>
    public decimal? MinPrice { get; set; }
    /// <summary>Maximum catalog price in the current working currency.</summary>
    public decimal? MaxPrice { get; set; }
    public bool? InStock { get; set; }
    public bool? HasDiscount { get; set; }
    public bool? ShowOnHomePage { get; set; }
    public bool? IsFeatured { get; set; }
    /// <summary>Filterable specification option IDs; OR within an attribute and AND across attributes.</summary>
    [MaxLength(StorefrontLimits.MaxCatalogFilterIds)] public int[]? SpecificationOptionIds { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context) =>
        ToSearchRequest().Validate(context);

    internal ProductSearchRequest ToSearchRequest() => new()
    {
        Search = Search, CategoryIds = CategoryIds, BrandIds = BrandIds,
        HasTierPrice = HasTierPrice, MinPrice = MinPrice, MaxPrice = MaxPrice, InStock = InStock,
        HasDiscount = HasDiscount, ShowOnHomePage = ShowOnHomePage, IsFeatured = IsFeatured, SpecificationOptionIds = SpecificationOptionIds, IncludePrice = false
    };
}
public sealed class CategorySearchRequest : SearchPageRequest
{
    [EnumDataType(typeof(NameSort))] public NameSort Sort { get; set; }
    [Range(0, int.MaxValue)] public int? ParentId { get; set; }
    public bool? ShowOnHomePage { get; set; }
}
public sealed class BrandSearchRequest : SearchPageRequest
{
    [EnumDataType(typeof(NameSort))] public NameSort Sort { get; set; }
}
#nullable restore
public sealed class OrderSearchRequest : DatedSearchPageRequest
{
    [EnumDataType(typeof(OrderSort))] public OrderSort Sort { get; set; }
    [StringLength(5)] public string CurrencyCode { get; set; }
    public decimal? MinTotal { get; set; }
    public decimal? MaxTotal { get; set; }

    public override IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        foreach (var error in base.Validate(context)) yield return error;
        if (MinTotal < 0 || MaxTotal < 0 || MinTotal > MaxTotal)
            yield return new ValidationResult("Invalid order total range.", new[] { nameof(MinTotal), nameof(MaxTotal) });
        if ((MinTotal.HasValue || MaxTotal.HasValue || Sort is OrderSort.TotalAsc or OrderSort.TotalDesc) && string.IsNullOrWhiteSpace(CurrencyCode))
            yield return new ValidationResult("Historical currency code is required for total filters or sorting.", new[] { nameof(CurrencyCode) });
    }

    public int? OrderStatusId { get; set; }
    public int? PaymentStatusId { get; set; }
    public int? ShippingStatusId { get; set; }
}

public sealed class VariantChoice
{
    [Range(1, int.MaxValue)] public int VariantAttributeId { get; set; }
    [Range(1, int.MaxValue)] public int ValueId { get; set; }
}

