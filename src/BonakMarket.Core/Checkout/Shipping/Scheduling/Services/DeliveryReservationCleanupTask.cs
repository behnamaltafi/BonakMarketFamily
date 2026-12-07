using System.Threading;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Data;
using BonakMarket.Scheduling;

namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Reconciles bounded batches of expired holds and cancelled, undispatched orders.</summary>
public sealed class DeliveryReservationCleanupTask(SmartDbContext db, IDeliveryReservationService reservations) : ITask
{
    /// <summary>Gets or sets the native logger.</summary>
    public ILogger Logger { get; set; } = NullLogger.Instance;

    /// <inheritdoc/>
    public async Task Run(TaskExecutionContext ctx, CancellationToken cancelToken = default)
    {
        var now = DateTime.UtcNow;
        var expired = await (from reservation in db.DeliveryReservations.AsNoTracking()
                             join slot in db.DeliverySlots on reservation.DeliverySlotId equals slot.Id
                             join schedule in db.DeliverySchedules on slot.DeliveryScheduleId equals schedule.Id
                             where reservation.Status == DeliveryReservationStatus.Held &&
                                 reservation.OrderId == null && reservation.ExpiresAtUtc <= now
                             orderby reservation.ExpiresAtUtc, reservation.Id
                             select new { reservation.Id, reservation.Version, reservation.CustomerId, schedule.StoreId })
            .Take(100).ToListAsync(cancelToken);

        foreach (var hold in expired)
        {
            cancelToken.ThrowIfCancellationRequested();
            try
            {
                await reservations.TryExpireHoldAsync(hold.StoreId, hold.CustomerId, hold.Id, hold.Version, cancelToken);
            }
            catch (OperationCanceledException) when (cancelToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Warn($"Delivery hold cleanup deferred: {ex.GetType().Name}");
            }
        }

        var cancelled = await (from reservation in db.DeliveryReservations.AsNoTracking()
                               join order in db.Orders.IgnoreQueryFilters() on reservation.OrderId equals (int?)order.Id
                               where reservation.Status == DeliveryReservationStatus.Confirmed &&
                                   (order.Deleted || order.OrderStatusId == (int)OrderStatus.Cancelled) &&
                                   order.ShippingStatusId == (int)ShippingStatus.NotYetShipped &&
                                   !db.Shipments.Any(x => x.OrderId == order.Id && x.ShippedDateUtc != null)
                               orderby reservation.Id
                               select new { reservation.Id, reservation.Version })
            .Take(100).ToListAsync(cancelToken);

        foreach (var allocation in cancelled)
        {
            cancelToken.ThrowIfCancellationRequested();
            try
            {
                await reservations.TryReleaseCancelledOrderAsync(allocation.Id, allocation.Version, cancelToken);
            }
            catch (OperationCanceledException) when (cancelToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Warn($"Cancelled delivery allocation cleanup deferred: {ex.GetType().Name}");
            }
        }
        // Confirmed capacity is never released by the provisional expiry path.
    }
}
