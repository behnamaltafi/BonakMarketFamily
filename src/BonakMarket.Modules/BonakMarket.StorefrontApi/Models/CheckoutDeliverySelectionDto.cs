#nullable enable

namespace BonakMarket.StorefrontApi.Models;

/// <summary>The selected hold and its actual expiration time, not a payment authorization.</summary>
public sealed record CheckoutDeliverySelectionDto(int DeliverySlotId, DateTimeOffset StartUtc,
    DateTimeOffset EndUtc, DateTimeOffset ExpiresAtUtc, string TimeZoneId);
