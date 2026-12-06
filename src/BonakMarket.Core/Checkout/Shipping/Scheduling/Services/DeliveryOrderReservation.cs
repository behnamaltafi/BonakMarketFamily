using System.Threading;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Data;

namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Bridges delivery allocations to the existing native order placement transaction.</summary>
internal static class DeliveryOrderReservation
{
    internal const string Required = "Checkout.DeliverySlotRequired";
    internal const string Unavailable = "Checkout.DeliverySlotUnavailable";

    internal static async Task<(string Error, DeliveryReservation Reservation, DeliverySlot Slot)> InspectAsync(
        SmartDbContext db, ProcessPaymentRequest request, int shippingMethodId, bool shippingRequired,
        CancellationToken cancellationToken = default)
    {
        bool supplied = request.DeliveryReservationId.HasValue || request.DeliveryReservationVersion.HasValue;

        // A recurring or recovered historical order does not inherit today's booking requirements.
        // External paid-order recovery with a delivery allocation is not released yet.
        if (!shippingRequired || request.IsRecurringPayment || request.IsOrderRecovery || shippingMethodId <= 0)
            return (supplied ? Unavailable : null, null, null);

        if (!supplied)
        {
            bool required = await db.DeliverySchedules.AnyAsync(x =>
                x.StoreId == request.StoreId && x.ShippingMethodId == shippingMethodId &&
                x.IsActive && x.IsSelectionRequired, cancellationToken);

            return (required ? Required : null, null, null);
        }

        if (request.OrderGuid == Guid.Empty || request.IsMultiOrder || request.IsUcpTransaction ||
            request.DeliveryReservationId.GetValueOrDefault() <= 0 ||
            request.DeliveryReservationVersion.GetValueOrDefault() <= 0)
            return (Unavailable, null, null);

        var now = DateTime.UtcNow;
        var reservation = await db.DeliveryReservations.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == request.DeliveryReservationId && x.Version == request.DeliveryReservationVersion &&
            x.OrderGuid == request.OrderGuid && x.CustomerId == request.CustomerId &&
            x.OrderId == null && x.Status == DeliveryReservationStatus.Held && x.ExpiresAtUtc > now,
            cancellationToken);

        if (reservation == null)
            return (Unavailable, null, null);

        // A valid hold retains its agreed window even if the cutoff passes or a
        // subsequent admin change closes that window to new allocations.
        var slot = await db.DeliverySlots.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == reservation.DeliverySlotId && x.StartUtc > now && x.AllocatedCount > 0 &&
            db.DeliverySchedules.Any(s => s.Id == x.DeliveryScheduleId &&
                s.StoreId == request.StoreId && s.ShippingMethodId == shippingMethodId),
            cancellationToken);

        return slot == null ? (Unavailable, null, null) : (null, reservation, slot);
    }

    internal static async Task<(string Error, DeliveryReservation Reservation)> ClaimAsync(
        SmartDbContext db, Order order, ProcessPaymentRequest request, int shippingMethodId, bool shippingRequired,
        CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction == null)
            throw new InvalidOperationException("Delivery confirmation requires the native order transaction.");

        var inspected = await InspectAsync(db, request, shippingMethodId, shippingRequired, cancellationToken);
        if (inspected.Error != null || inspected.Reservation == null)
            return (inspected.Error, null);

        var reservation = inspected.Reservation;
        var slot = inspected.Slot;
        var now = DateTime.UtcNow;

        // Match the slot-first lock ordering of hold/release/swap. Claiming
        // capacity is not a second allocation. The slot counter stays unchanged.
        int locked = await db.DeliverySlots.Where(x => x.Id == slot.Id && x.StartUtc > now &&
                x.StartUtc == slot.StartUtc && x.EndUtc == slot.EndUtc && x.AllocatedCount > 0)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.AllocatedCount, x => x.AllocatedCount), cancellationToken);

        if (locked != 1)
            return (Unavailable, null);

        now = DateTime.UtcNow;
        if (slot.StartUtc <= now)
            return (Unavailable, null);

        int claimed = await db.DeliveryReservations.Where(x => x.Id == reservation.Id &&
                x.Version == reservation.Version && x.DeliverySlotId == slot.Id &&
                x.CustomerId == request.CustomerId && x.OrderGuid == request.OrderGuid &&
                x.OrderId == null && x.Status == DeliveryReservationStatus.Held && x.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, DeliveryReservationStatus.PaymentPending)
                .SetProperty(x => x.Version, x => x.Version + 1)
                .SetProperty(x => x.ExpiresAtUtc, (DateTime?)null)
                .SetProperty(x => x.UpdatedOnUtc, now), cancellationToken);

        if (claimed != 1)
            return (Unavailable, null);

        reservation.Version++;
        reservation.Status = DeliveryReservationStatus.PaymentPending;
        order.DeliverySlotId = slot.Id;
        order.ScheduledDeliveryStartUtc = slot.StartUtc;
        order.ScheduledDeliveryEndUtc = slot.EndUtc;
        order.ScheduledDeliveryTimeZoneId = await db.DeliverySchedules.Where(x => x.Id == slot.DeliveryScheduleId)
            .Select(x => x.TimeZoneId).SingleAsync(cancellationToken);
        return (null, reservation);
    }

    internal static async Task CompleteAsync(SmartDbContext db, DeliveryReservation reservation, Order order,
        CancellationToken cancellationToken)
    {
        if (reservation == null)
            return;

        if (db.Database.CurrentTransaction == null || order.Id <= 0 ||
            order.OrderGuid != reservation.OrderGuid || order.CustomerId != reservation.CustomerId ||
            order.DeliverySlotId != reservation.DeliverySlotId)
            throw new InvalidOperationException("The delivery allocation does not match the persisted order.");

        var now = DateTime.UtcNow;
        int confirmed = await db.DeliveryReservations.Where(x => x.Id == reservation.Id &&
                x.Version == reservation.Version && x.OrderId == null &&
                x.Status == DeliveryReservationStatus.PaymentPending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, DeliveryReservationStatus.Confirmed)
                .SetProperty(x => x.OrderId, order.Id)
                .SetProperty(x => x.Version, x => x.Version + 1)
                .SetProperty(x => x.UpdatedOnUtc, now), cancellationToken);

        if (confirmed != 1)
            throw new InvalidOperationException("The delivery allocation could not be committed.");
    }
}
