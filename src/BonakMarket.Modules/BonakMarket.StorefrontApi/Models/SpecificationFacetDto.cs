#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>Filterable option counts grouped by their native specification attribute.</summary>
public sealed record SpecificationFacetDto(int AttributeId, string Name, IReadOnlyList<CatalogFacetValueDto> Options);
