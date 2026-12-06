#nullable enable

using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Versioned checkout selection of a materialized delivery window.</summary>
public sealed class CheckoutDeliverySlotRequest
{
    [Range(1, int.MaxValue)] public int Revision { get; set; }
    [Range(1, int.MaxValue)] public int DeliverySlotId { get; set; }
}

/// <summary>UTC boundaries are explicit offsets; the schedule time zone determines local display.</summary>
public sealed record DeliverySlotDto(int Id, DateTimeOffset StartUtc, DateTimeOffset EndUtc, bool IsAvailable);

/// <summary>Available and full windows grouped by the store's local calendar date.</summary>
public sealed record DeliveryDayDto(DateOnly Date, IReadOnlyList<DeliverySlotDto> Slots);

/// <summary>The selected hold and its actual expiration time, not a payment authorization.</summary>
public sealed record CheckoutDeliverySelectionDto(int DeliverySlotId, DateTimeOffset StartUtc,
    DateTimeOffset EndUtc, DateTimeOffset ExpiresAtUtc, string TimeZoneId);

/// <summary>Availability for the current native shipping method.</summary>
public sealed record CheckoutDeliverySlotsDto(bool IsEnabled, bool IsRequired, string? TimeZoneId,
    IReadOnlyList<DeliveryDayDto> Days, CheckoutDeliverySelectionDto? SelectedSlot);
