#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>One display section. Only the collection corresponding to its type is populated.</summary>
public sealed record HomepageSectionDto(int Id, string Type, string Title)
{
    public IReadOnlyList<ProductDto> Products { get; init; } = Array.Empty<ProductDto>();
    public IReadOnlyList<CategoryDto> Categories { get; init; } = Array.Empty<CategoryDto>();
    public IReadOnlyList<BrandDto> Brands { get; init; } = Array.Empty<BrandDto>();
    public IReadOnlyList<HomepageBannerDto> Banners { get; init; } = Array.Empty<HomepageBannerDto>();
}
