#nullable enable
using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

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
