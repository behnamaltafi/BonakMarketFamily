#nullable enable

using System.Threading;

namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Allocates and releases provisional delivery capacity independently of a checkout transport.</summary>
public interface IDeliveryReservationService
{
    /// <summary>
    /// Holds capacity for an owned checkout identity and a previously validated native shipping method.
    /// Returns null if unavailable or if another live hold exists for the identity.
    /// </summary>
    Task<DeliveryReservation?> TryHoldAsync(int storeId, int customerId, int shippingMethodId,
        Guid orderGuid, int slotId, CancellationToken cancellationToken = default);

    /// <summary>Atomically replaces a live hold; failure leaves the old allocation intact.</summary>
    Task<DeliveryReservation?> TryReplaceHoldAsync(int storeId, int customerId, int shippingMethodId,
        Guid orderGuid, int reservationId, int version, int slotId, CancellationToken cancellationToken = default);

    /// <summary>Releases only the specified version of an owned provisional hold.</summary>
    Task<bool> TryReleaseHoldAsync(int storeId, int customerId, int reservationId,
        int version, CancellationToken cancellationToken = default);

    /// <summary>Releases only an expired provisional hold; never releases confirmed capacity.</summary>
    Task<bool> TryExpireHoldAsync(int storeId, int customerId, int reservationId,
        int version, CancellationToken cancellationToken = default);
    /// <summary>Releases a confirmed allocation only for a cancelled or deleted order that has not been dispatched.</summary>
    Task<bool> TryReleaseCancelledOrderAsync(int reservationId, int version, CancellationToken cancellationToken = default);

    /// <summary>Attempts to release the confirmed capacity for a persisted cancelled or deleted order.</summary>
    Task<bool> TryReleaseForOrderAsync(int orderId, CancellationToken cancellationToken = default);

    /// <summary>Atomically moves a confirmed, undispatched order to another slot of its original schedule and records an internal order note.</summary>
    Task<bool> TryRescheduleOrderAsync(int storeId, int orderId, int expectedVersion, int slotId,
        int actorId, string reason, CancellationToken cancellationToken = default);
}
