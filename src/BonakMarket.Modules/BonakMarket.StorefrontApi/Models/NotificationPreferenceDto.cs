#nullable enable

namespace BonakMarket.StorefrontApi.Models;

/// <summary>A supported notification rule and the customer's stored choice.</summary>
public sealed record NotificationPreferenceDto(string Category, string Channel, bool Enabled, bool AllowedByStorePolicy);
