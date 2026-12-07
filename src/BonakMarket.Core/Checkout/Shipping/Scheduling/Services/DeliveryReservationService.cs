using System.Data;
using System.Globalization;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Localization;

namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <inheritdoc/>
public sealed class DeliveryReservationService(IDbContextFactory<SmartDbContext> dbFactory, ILocalizationService localization = null) : IDeliveryReservationService
{
    /// <inheritdoc/>
    public async Task<DeliveryReservation> TryHoldAsync(int storeId, int customerId, int shippingMethodId,
        Guid orderGuid, int slotId, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(customerId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(shippingMethodId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotId);

        if (orderGuid == Guid.Empty)
            throw new ArgumentException("A stable checkout identity is required.", nameof(orderGuid));

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var slot = await db.DeliverySlots.AsNoTracking().SingleOrDefaultAsync(x => x.Id == slotId, cancellationToken);
        if (slot == null || !slot.IsActive)
            return null;

        var schedule = await db.DeliverySchedules.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == slot.DeliveryScheduleId && x.StoreId == storeId && x.ShippingMethodId == shippingMethodId,
            cancellationToken);

        var now = DateTime.UtcNow;
        if (schedule == null || !DeliveryCalendar.IsBookable(schedule, slot.StartUtc, now))
            return null;

        var existing = await db.DeliveryReservations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.OrderGuid == orderGuid, cancellationToken);

        if (existing != null)
        {
            if (existing.CustomerId != customerId || existing.OrderId.HasValue ||
                !await OwnedSlotAsync(db, existing.DeliverySlotId, storeId, cancellationToken))
                return null;

            if (existing.Status == DeliveryReservationStatus.Held)
            {
                // A retry never increases the counter or extends the original expiry.
                return existing.DeliverySlotId == slotId && existing.ExpiresAtUtc > now ? existing : null;
            }

            if (existing.Status != DeliveryReservationStatus.Released && existing.Status != DeliveryReservationStatus.Expired)
                return null;
        }

        if (await db.Orders.IgnoreQueryFilters().AnyAsync(x => x.OrderGuid == orderGuid, cancellationToken))
            return null;

        // The database, not a local lock or a prior count query, grants the last available capacity.
        int allocated = await AllocateAsync(db, slot, schedule, now, cancellationToken);

        if (allocated != 1)
            return null;

        now = DateTime.UtcNow;
        if (!DeliveryCalendar.IsBookable(schedule, slot.StartUtc, now))
            return null;

        var expires = now.AddMinutes(schedule.ReservationTimeoutMinutes);
        if (expires > slot.StartUtc)
            expires = slot.StartUtc;

        DeliveryReservation reservation;
        if (existing == null)
        {
            reservation = new DeliveryReservation
            {
                DeliverySlotId = slotId,
                CustomerId = customerId,
                OrderGuid = orderGuid,
                Status = DeliveryReservationStatus.Held,
                Version = 1,
                CreatedOnUtc = now,
                UpdatedOnUtc = now,
                ExpiresAtUtc = expires
            };

            db.DeliveryReservations.Add(reservation);
            // The unique order GUID also protects a concurrent insert for a different slot.
            // A uniqueness conflict rolls back the counter; the caller can re-read/retry.
            await db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            int updated = await db.DeliveryReservations
                .Where(x => x.Id == existing.Id && x.Version == existing.Version && x.CustomerId == customerId &&
                    x.OrderId == null && (x.Status == DeliveryReservationStatus.Released || x.Status == DeliveryReservationStatus.Expired))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.DeliverySlotId, slotId)
                    .SetProperty(x => x.Status, DeliveryReservationStatus.Held)
                    .SetProperty(x => x.Version, x => x.Version + 1)
                    .SetProperty(x => x.ExpiresAtUtc, expires)
                    .SetProperty(x => x.UpdatedOnUtc, now), cancellationToken);

            if (updated != 1)
                return null;

            existing.DeliverySlotId = slotId;
            existing.Status = DeliveryReservationStatus.Held;
            existing.Version++;
            existing.ExpiresAtUtc = expires;
            existing.UpdatedOnUtc = now;
            reservation = existing;
        }

        await transaction.CommitAsync(cancellationToken);
        return reservation;
    }

    /// <inheritdoc/>
    public async Task<DeliveryReservation> TryReplaceHoldAsync(int storeId, int customerId, int shippingMethodId,
        Guid orderGuid, int reservationId, int version, int slotId, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(customerId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(shippingMethodId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reservationId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotId);

        if (orderGuid == Guid.Empty)
            throw new ArgumentException("A stable checkout identity is required.", nameof(orderGuid));

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTime.UtcNow;

        var existing = await db.DeliveryReservations.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == reservationId && x.OrderGuid == orderGuid && x.CustomerId == customerId &&
            x.OrderId == null && x.Version == version && x.Status == DeliveryReservationStatus.Held &&
            x.ExpiresAtUtc > now, cancellationToken);
        if (existing == null)
            return null;

        var slot = await db.DeliverySlots.AsNoTracking().SingleOrDefaultAsync(x => x.Id == slotId, cancellationToken);
        if (slot == null || !slot.IsActive)
            return null;

        var schedule = await db.DeliverySchedules.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == slot.DeliveryScheduleId && x.StoreId == storeId && x.ShippingMethodId == shippingMethodId,
            cancellationToken);
        if (schedule == null || !DeliveryCalendar.IsBookable(schedule, slot.StartUtc, now) ||
            !await db.DeliverySlots.AnyAsync(x => x.Id == existing.DeliverySlotId &&
                x.DeliveryScheduleId == schedule.Id, cancellationToken))
            return null;

        if (existing.DeliverySlotId == slotId)
            return existing;

        // Acquire both slot row locks in stable ID order. Any failed allocation,
        // decrement or version change rolls back the entire swap.
        foreach (int id in new[] { existing.DeliverySlotId, slotId }.OrderBy(x => x))
        {
            int affected = id == slotId
                ? await AllocateAsync(db, slot, schedule, now, cancellationToken)
                : await db.DeliverySlots.Where(x => x.Id == id && x.AllocatedCount > 0)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.AllocatedCount, x => x.AllocatedCount - 1), cancellationToken);

            if (affected != 1)
                return null;
        }

        now = DateTime.UtcNow;
        if (existing.ExpiresAtUtc <= now || !DeliveryCalendar.IsBookable(schedule, slot.StartUtc, now))
            return null;

        var expires = existing.ExpiresAtUtc.Value;
        if (expires > slot.StartUtc)
            expires = slot.StartUtc;

        int updated = await db.DeliveryReservations
            .Where(x => x.Id == reservationId && x.Version == version && x.DeliverySlotId == existing.DeliverySlotId &&
                x.CustomerId == customerId && x.OrderGuid == orderGuid && x.OrderId == null &&
                x.Status == DeliveryReservationStatus.Held && x.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.DeliverySlotId, slotId)
                .SetProperty(x => x.Version, x => x.Version + 1)
                .SetProperty(x => x.ExpiresAtUtc, expires)
                .SetProperty(x => x.UpdatedOnUtc, now), cancellationToken);

        if (updated != 1)
            return null;

        await transaction.CommitAsync(cancellationToken);
        existing.DeliverySlotId = slotId;
        existing.Version++;
        existing.ExpiresAtUtc = expires;
        existing.UpdatedOnUtc = now;
        return existing;
    }

    private static Task<int> AllocateAsync(SmartDbContext db, DeliverySlot slot, DeliverySchedule schedule,
        DateTime now, CancellationToken cancellationToken)
        => db.DeliverySlots
            .Where(x => x.Id == slot.Id && x.IsActive && x.StartUtc == slot.StartUtc && x.EndUtc == slot.EndUtc &&
                x.StartUtc > now && x.AllocatedCount >= 0 && x.AllocatedCount < x.Capacity &&
                db.DeliverySchedules.Any(s => s.Id == x.DeliveryScheduleId && s.IsActive &&
                    s.StoreId == schedule.StoreId && s.ShippingMethodId == schedule.ShippingMethodId &&
                    s.Version == schedule.Version &&
                    s.MinimumLeadTimeMinutes == schedule.MinimumLeadTimeMinutes &&
                    s.MaxBookingDays == schedule.MaxBookingDays &&
                    s.ReservationTimeoutMinutes == schedule.ReservationTimeoutMinutes &&
                    s.TimeZoneId == schedule.TimeZoneId))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.AllocatedCount, x => x.AllocatedCount + 1), cancellationToken);

    /// <inheritdoc/>
    public Task<bool> TryReleaseHoldAsync(int storeId, int customerId, int reservationId,
        int version, CancellationToken cancellationToken = default)
        => ReleaseAsync(storeId, customerId, reservationId, version, false, cancellationToken);

    /// <inheritdoc/>
    public Task<bool> TryExpireHoldAsync(int storeId, int customerId, int reservationId,
        int version, CancellationToken cancellationToken = default)
        => ReleaseAsync(storeId, customerId, reservationId, version, true, cancellationToken);

    private async Task<bool> ReleaseAsync(int storeId, int customerId, int reservationId,
        int version, bool expireOnly, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(customerId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reservationId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var now = DateTime.UtcNow;
        var reservation = await db.DeliveryReservations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == reservationId && x.CustomerId == customerId &&
                x.Version == version && x.OrderId == null && x.Status == DeliveryReservationStatus.Held,
                cancellationToken);

        if (reservation == null || (expireOnly && (!reservation.ExpiresAtUtc.HasValue || reservation.ExpiresAtUtc > now)) ||
            !await OwnedSlotAsync(db, reservation.DeliverySlotId, storeId, cancellationToken))
            return false;

        // Lock the slot before the reservation, matching the allocation path.
        int freed = await db.DeliverySlots
            .Where(x => x.Id == reservation.DeliverySlotId && x.AllocatedCount > 0)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.AllocatedCount, x => x.AllocatedCount - 1), cancellationToken);

        if (freed != 1)
            return false;

        var target = expireOnly ? DeliveryReservationStatus.Expired : DeliveryReservationStatus.Released;
        int updated = await db.DeliveryReservations
            .Where(x => x.Id == reservationId && x.Version == version && x.DeliverySlotId == reservation.DeliverySlotId &&
                x.CustomerId == customerId && x.OrderId == null && x.Status == DeliveryReservationStatus.Held &&
                (!expireOnly || x.ExpiresAtUtc <= now))
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, target)
                .SetProperty(x => x.Version, x => x.Version + 1)
                .SetProperty(x => x.ExpiresAtUtc, (DateTime?)null)
                .SetProperty(x => x.UpdatedOnUtc, now), cancellationToken);

        if (updated != 1)
            return false;

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <inheritdoc/>
    public async Task<bool> TryReleaseCancelledOrderAsync(int reservationId, int version,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reservationId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var reservation = await db.DeliveryReservations.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == reservationId && x.Version == version && x.OrderId != null &&
            x.Status == DeliveryReservationStatus.Confirmed, cancellationToken);

        if (reservation == null)
            return false;

        // Never free a partially or fully dispatched order. Ignore the native
        // soft-delete filter so deleted orders can be reconciled as well.
        bool cancelled = await db.Orders.IgnoreQueryFilters().AnyAsync(x =>
            x.Id == reservation.OrderId && x.OrderGuid == reservation.OrderGuid &&
            x.CustomerId == reservation.CustomerId && x.DeliverySlotId == reservation.DeliverySlotId &&
            (x.Deleted || x.OrderStatusId == (int)OrderStatus.Cancelled) &&
            x.ShippingStatusId == (int)ShippingStatus.NotYetShipped &&
            !db.Shipments.Any(s => s.OrderId == x.Id && s.ShippedDateUtc != null), cancellationToken);

        if (!cancelled)
            return false;

        int freed = await db.DeliverySlots.Where(x => x.Id == reservation.DeliverySlotId && x.AllocatedCount > 0)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.AllocatedCount, x => x.AllocatedCount - 1), cancellationToken);

        if (freed != 1)
            return false;

        var now = DateTime.UtcNow;
        int updated = await db.DeliveryReservations.Where(x => x.Id == reservationId &&
                x.Version == version && x.OrderId == reservation.OrderId &&
                x.DeliverySlotId == reservation.DeliverySlotId && x.Status == DeliveryReservationStatus.Confirmed)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, DeliveryReservationStatus.Released)
                .SetProperty(x => x.Version, x => x.Version + 1)
                .SetProperty(x => x.UpdatedOnUtc, now), cancellationToken);

        if (updated != 1)
            return false;

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <inheritdoc/>
    public async Task<bool> TryReleaseForOrderAsync(int orderId, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(orderId);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var reservation = await db.DeliveryReservations.AsNoTracking()
            .Where(x => x.OrderId == orderId && x.Status == DeliveryReservationStatus.Confirmed)
            .Select(x => new { x.Id, x.Version }).SingleOrDefaultAsync(cancellationToken);

        return reservation != null && await TryReleaseCancelledOrderAsync(reservation.Id, reservation.Version, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<bool> TryRescheduleOrderAsync(int storeId, int orderId, int expectedVersion, int slotId,
        int actorId, string reason, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(orderId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(expectedVersion);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(actorId);
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
            throw new ArgumentException("A reason of up to 500 characters is required.", nameof(reason));

        const string defaultNote = "Delivery window changed by administrator #{0}: {1} – {2} to {3} – {4} (UTC). Reason: {5}";
        var noteFormat = localization?.GetResource("Admin.Orders.DeliveryReschedule.Note", defaultValue: defaultNote) ?? defaultNote;

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        // Serializable reads protect the order and shipment eligibility until commit.
        // Conflicting order/slot updates can deadlock; the caller must reload, not replay.
        var order = await db.Orders.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == orderId && x.StoreId == storeId && x.DeliverySlotId != null &&
            (x.OrderStatusId == (int)OrderStatus.Pending || x.OrderStatusId == (int)OrderStatus.Processing) &&
            x.ShippingStatusId == (int)ShippingStatus.NotYetShipped &&
            !db.Shipments.Any(s => s.OrderId == x.Id && s.ShippedDateUtc != null), cancellationToken);

        if (order == null || !order.ScheduledDeliveryStartUtc.HasValue || !order.ScheduledDeliveryEndUtc.HasValue)
            return false;

        var allocation = await db.DeliveryReservations.AsNoTracking().SingleOrDefaultAsync(x =>
            x.OrderId == order.Id && x.OrderGuid == order.OrderGuid && x.CustomerId == order.CustomerId &&
            x.DeliverySlotId == order.DeliverySlotId && x.Version == expectedVersion &&
            x.Status == DeliveryReservationStatus.Confirmed, cancellationToken);
        if (allocation == null)
            return false;

        var previous = await db.DeliverySlots.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == allocation.DeliverySlotId, cancellationToken);
        var target = await db.DeliverySlots.AsNoTracking().SingleOrDefaultAsync(x => x.Id == slotId, cancellationToken);
        if (previous == null || target == null || target.Id == previous.Id ||
            target.DeliveryScheduleId != previous.DeliveryScheduleId || !target.IsActive)
            return false;

        var schedule = await db.DeliverySchedules.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == previous.DeliveryScheduleId && x.StoreId == storeId && x.IsActive, cancellationToken);
        var now = DateTime.UtcNow;
        if (schedule == null || !DeliveryCalendar.IsBookable(schedule, target.StartUtc, now))
            return false;

        foreach (int id in new[] { previous.Id, target.Id }.OrderBy(x => x))
        {
            int affected = id == target.Id
                ? await AllocateAsync(db, target, schedule, now, cancellationToken)
                : await db.DeliverySlots.Where(x => x.Id == id && x.AllocatedCount > 0)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.AllocatedCount, x => x.AllocatedCount - 1), cancellationToken);
            if (affected != 1)
                return false;
        }

        now = DateTime.UtcNow;
        if (!DeliveryCalendar.IsBookable(schedule, target.StartUtc, now))
            return false;

        int moved = await db.DeliveryReservations.Where(x => x.Id == allocation.Id &&
            x.OrderId == order.Id && x.Version == expectedVersion && x.DeliverySlotId == previous.Id &&
            x.Status == DeliveryReservationStatus.Confirmed)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.DeliverySlotId, target.Id)
                .SetProperty(x => x.Version, x => x.Version + 1)
                .SetProperty(x => x.UpdatedOnUtc, now), cancellationToken);

        if (moved != 1)
            return false;

        int updated = await db.Orders.Where(x => x.Id == order.Id && x.StoreId == storeId &&
            x.DeliverySlotId == previous.Id &&
            (x.OrderStatusId == (int)OrderStatus.Pending || x.OrderStatusId == (int)OrderStatus.Processing) &&
            x.ShippingStatusId == (int)ShippingStatus.NotYetShipped &&
            !db.Shipments.Any(s => s.OrderId == x.Id && s.ShippedDateUtc != null))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.DeliverySlotId, target.Id)
                .SetProperty(x => x.ScheduledDeliveryStartUtc, target.StartUtc)
                .SetProperty(x => x.ScheduledDeliveryEndUtc, target.EndUtc)
                .SetProperty(x => x.ScheduledDeliveryTimeZoneId, schedule.TimeZoneId)
                .SetProperty(x => x.UpdatedOnUtc, now), cancellationToken);

        if (updated != 1)
            return false;

        static string Utc(DateTime date) => DateTime.SpecifyKind(date, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture);
        db.OrderNotes.Add(new OrderNote
        {
            OrderId = order.Id,
            DisplayToCustomer = false,
            CreatedOnUtc = now,
            Note = string.Format(CultureInfo.InvariantCulture, noteFormat, actorId,
                Utc(order.ScheduledDeliveryStartUtc.Value), Utc(order.ScheduledDeliveryEndUtc.Value),
                Utc(target.StartUtc), Utc(target.EndUtc), reason.Trim())
        });
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return true;
    }

    private static Task<bool> OwnedSlotAsync(SmartDbContext db, int slotId, int storeId, CancellationToken cancellationToken)
        => db.DeliverySlots.AnyAsync(x => x.Id == slotId &&
            db.DeliverySchedules.Any(s => s.Id == x.DeliveryScheduleId && s.StoreId == storeId), cancellationToken);
}
