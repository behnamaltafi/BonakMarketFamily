#nullable enable

namespace BonakMarket.StorefrontApi.Models;

/// <summary>UTC boundaries are explicit offsets; the schedule time zone determines local display.</summary>
public sealed record DeliverySlotDto(int Id, DateTimeOffset StartUtc, DateTimeOffset EndUtc, bool IsAvailable);
