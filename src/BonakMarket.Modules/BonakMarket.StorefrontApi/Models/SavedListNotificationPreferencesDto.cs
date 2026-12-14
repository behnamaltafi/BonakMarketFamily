namespace BonakMarket.StorefrontApi.Models;

/// <summary>Alert preferences persisted for one private shopping list.</summary>
public sealed record SavedListNotificationPreferencesDto(bool BackInStock, bool PriceDrop, bool Discount);
