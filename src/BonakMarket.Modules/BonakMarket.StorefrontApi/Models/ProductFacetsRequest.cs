#nullable enable
using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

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
