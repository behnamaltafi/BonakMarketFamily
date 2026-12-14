#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>A configured native choice. PreSelected is a display hint, not customer consent.</summary>
public sealed record CheckoutAttributeValueDto(int Id, string Name, bool PreSelected);
