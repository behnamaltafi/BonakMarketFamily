#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>A supported list control and its explicit provisional selection.</summary>
public sealed record CheckoutAttributeOptionDto(int Id, string Name, bool Required, bool Multiple,
    IReadOnlyList<CheckoutAttributeValueDto> Values, IReadOnlyList<int> SelectedValueIds);
