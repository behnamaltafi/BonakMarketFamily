#nullable enable
using System.ComponentModel.DataAnnotations;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.StorefrontApi.Models;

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
