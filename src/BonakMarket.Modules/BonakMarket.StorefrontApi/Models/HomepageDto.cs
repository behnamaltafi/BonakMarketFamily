#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>Ordered app homepage sections for the current customer and store.</summary>
public sealed record HomepageDto(IReadOnlyList<HomepageSectionDto> Sections);
