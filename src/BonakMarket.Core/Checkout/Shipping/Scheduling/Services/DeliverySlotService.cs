using System.Data;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;

namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <inheritdoc/>
public sealed class DeliverySlotService(IDbContextFactory<SmartDbContext> dbFactory) : IDeliverySlotService
{
    /// <inheritdoc/>
    public async Task<IReadOnlyList<DeliverySlot>> GetBookableAsync(int storeId, int shippingMethodId,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(shippingMethodId);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var schedule = await db.DeliverySchedules.AsNoTracking().SingleOrDefaultAsync(x =>
            x.StoreId == storeId && x.ShippingMethodId == shippingMethodId && x.IsActive, cancellationToken);

        if (schedule == null)
            return Array.Empty<DeliverySlot>();

        var now = DateTime.UtcNow;
        var (zone, earliest, lastDate) = DeliveryCalendar.GetBookingWindow(schedule, now);
        var slots = await db.DeliverySlots.AsNoTracking()
            .Where(x => x.DeliveryScheduleId == schedule.Id && x.IsActive &&
                x.StartUtc > now && x.StartUtc >= earliest)
            .OrderBy(x => x.StartUtc).ToListAsync(cancellationToken);

        // A rolling horizon is defined in local calendar dates, not 24-hour intervals.
        return slots.Where(x => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(x.StartUtc, DateTimeKind.Utc), zone)) <= lastDate).ToList();
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<DeliverySlot>> RefreshAsync(int storeId, int shippingMethodId,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(shippingMethodId);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        // Keep configuration and materialization consistent. Unique slot keys and
        // the transaction prevent concurrent refreshes from creating duplicates.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var schedule = await db.DeliverySchedules.AsNoTracking().SingleOrDefaultAsync(x =>
            x.StoreId == storeId && x.ShippingMethodId == shippingMethodId, cancellationToken);
        if (schedule == null)
            return Array.Empty<DeliverySlot>();

        var result = await ReconcileAsync(db, schedule, DateTime.UtcNow, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    internal static async Task<IReadOnlyList<DeliverySlot>> ReconcileAsync(SmartDbContext db,
        DeliverySchedule schedule, DateTime now, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction == null)
            throw new InvalidOperationException("Slot reconciliation requires a transaction.");

        var weekly = await db.DeliveryWeeklyRules.AsNoTracking()
            .Where(x => x.DeliveryScheduleId == schedule.Id && x.IsActive).ToListAsync(cancellationToken);
        var exceptions = await db.DeliveryScheduleExceptions.AsNoTracking()
            .Where(x => x.DeliveryScheduleId == schedule.Id).ToListAsync(cancellationToken);
        var candidates = DeliveryCalendar.BuildSlots(schedule, weekly, exceptions, now);
        var existing = await db.DeliverySlots
            .Where(x => x.DeliveryScheduleId == schedule.Id && (x.EndUtc > now || x.IsActive))
            .OrderBy(x => x.Id).ToListAsync(cancellationToken);

        var slots = DeliverySlotReconciler.Apply(existing, candidates);
        db.DeliverySlots.AddRange(slots.Where(x => x.Id == 0));
        await db.SaveChangesAsync(cancellationToken);
        return slots.OrderBy(x => x.StartUtc).ToList();
    }
}
