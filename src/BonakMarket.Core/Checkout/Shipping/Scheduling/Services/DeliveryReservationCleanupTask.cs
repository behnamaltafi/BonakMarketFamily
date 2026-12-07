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
        await ExpireHoldsAsync(now, cancelToken);
        await ReleaseCancelledOrdersAsync(cancelToken);
    }

    private const int BatchSize = 100;
    private const int MaxBatches = 5;

    private async Task ExpireHoldsAsync(DateTime now, CancellationToken ct)
    {
        int lastId = 0;
        for (int batch = 0; batch < MaxBatches; batch++)
        {
            var expired = await (from reservation in db.DeliveryReservations.AsNoTracking()
                                 join slot in db.DeliverySlots on reservation.DeliverySlotId equals slot.Id
                                 join schedule in db.DeliverySchedules on slot.DeliveryScheduleId equals schedule.Id
                                 where reservation.Id > lastId && reservation.Status == DeliveryReservationStatus.Held &&
                                     reservation.OrderId == null && reservation.ExpiresAtUtc <= now
                                 orderby reservation.Id
                                 select new { reservation.Id, reservation.Version, reservation.CustomerId, schedule.StoreId })
                .Take(BatchSize).ToListAsync(ct);

            foreach (var hold in expired)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    await reservations.TryExpireHoldAsync(hold.StoreId, hold.CustomerId, hold.Id, hold.Version, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Logger.Warn(ex, $"Delivery hold {hold.Id} cleanup deferred.");
                }
            }

            if (expired.Count < BatchSize)
                return;

            // Advance even if individual rows failed. Do not select the same
            // failing records repeatedly within a single run.
            lastId = expired[^1].Id;
        }
    }

    private async Task ReleaseCancelledOrdersAsync(CancellationToken ct)
    {
        int lastId = 0;
        for (int batch = 0; batch < MaxBatches; batch++)
        {
            var cancelled = await (from reservation in db.DeliveryReservations.AsNoTracking()
                                   join order in db.Orders.IgnoreQueryFilters() on reservation.OrderId equals (int?)order.Id
                                   where reservation.Id > lastId && reservation.Status == DeliveryReservationStatus.Confirmed &&
                                       (order.Deleted || order.OrderStatusId == (int)OrderStatus.Cancelled) &&
                                       order.ShippingStatusId == (int)ShippingStatus.NotYetShipped &&
                                       !db.Shipments.Any(x => x.OrderId == order.Id && x.ShippedDateUtc != null)
                                   orderby reservation.Id
                                   select new { reservation.Id, reservation.Version })
                .Take(BatchSize).ToListAsync(ct);

            foreach (var allocation in cancelled)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    await reservations.TryReleaseCancelledOrderAsync(allocation.Id, allocation.Version, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Logger.Warn(ex, $"Cancelled delivery allocation {allocation.Id} cleanup deferred.");
                }
            }

            if (cancelled.Count < BatchSize)
                return;

            lastId = cancelled[^1].Id;
        }
    }
}
