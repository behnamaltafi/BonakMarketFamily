#nullable enable

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Available and full windows grouped by the store's local calendar date.</summary>
public sealed record DeliveryDayDto(DateOnly Date, IReadOnlyList<DeliverySlotDto> Slots);
