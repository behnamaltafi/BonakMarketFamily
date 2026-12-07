#nullable enable

using System.Threading;

namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Materializes native-method delivery windows without altering reservations.</summary>
public interface IDeliverySlotService
{
    /// <summary>Reads currently bookable persisted windows without modifying the calendar.</summary>
    Task<IReadOnlyList<DeliverySlot>> GetBookableAsync(int storeId, int shippingMethodId, CancellationToken cancellationToken = default);

    /// <summary>Reconciles the rolling booking horizon for the specified store and native shipping method.</summary>
    Task<IReadOnlyList<DeliverySlot>> RefreshAsync(int storeId, int shippingMethodId, CancellationToken cancellationToken = default);
}
