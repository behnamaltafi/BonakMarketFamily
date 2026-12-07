#nullable enable

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Availability for the current native shipping method.</summary>
public sealed record CheckoutDeliverySlotsDto(bool IsEnabled, bool IsRequired, string? TimeZoneId,
    IReadOnlyList<DeliveryDayDto> Days, CheckoutDeliverySelectionDto? SelectedSlot);
