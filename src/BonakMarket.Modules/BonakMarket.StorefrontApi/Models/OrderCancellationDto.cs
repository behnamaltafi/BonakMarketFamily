#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>Persisted native order cancellation status, not a financial refund.</summary>
public sealed record OrderCancellationDto(int OrderId, OrderStatusDto OrderStatus);
