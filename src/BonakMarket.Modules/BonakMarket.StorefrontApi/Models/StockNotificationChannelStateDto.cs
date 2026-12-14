#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>Available channel choices and the customer's current request, if any.</summary>
public sealed record StockNotificationChannelStateDto(int ProductId, StockSubscriptionChannelDto? Subscription,
    IReadOnlyList<string> AvailableChannels);
