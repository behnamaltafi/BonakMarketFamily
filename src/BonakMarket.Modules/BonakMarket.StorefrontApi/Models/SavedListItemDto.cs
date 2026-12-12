#nullable enable

namespace BonakMarket.StorefrontApi.Models;

/// <summary>A saved selection with current catalog data, when the product is visible.</summary>
public sealed record SavedListItemDto(int Id, int ProductId, int Quantity, IReadOnlyList<VariantChoice> Variants,
    ProductDto? Product, DateTime CreatedOnUtc, DateTime UpdatedOnUtc);
