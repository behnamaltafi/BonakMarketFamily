#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>The selected channel and durable queue state of an owned request.</summary>
public sealed record StockSubscriptionChannelDto(int Id, int ProductId, string Channel,
    DateTime CreatedOnUtc, bool Queued);
