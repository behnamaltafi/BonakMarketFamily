#nullable enable

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Supported notification rules for the current customer and store.</summary>
public sealed record NotificationPreferencesDto(IReadOnlyList<NotificationPreferenceDto> Items);
