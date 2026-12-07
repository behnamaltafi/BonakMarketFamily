#nullable enable

using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Checkout.Shipping.Scheduling;
using BonakMarket.Core.Data;
using BonakMarket.Data;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Thin authenticated checkout adapter over the native shipping scheduling services.</summary>
public sealed class CheckoutDeliveryService(SmartDbContext db, StorefrontRequestContext request,
    IDeliverySlotService slots, IDeliveryReservationService reservations)
{
    internal bool IsSupported => db.DataProvider.ProviderType == DbSystemType.SqlServer;

    internal Task<DeliverySchedule?> PolicyAsync(CheckoutDraft draft, CancellationToken ct)
    {
        int methodId = draft.Shipping?.Id ?? 0;
        if (!IsSupported || methodId <= 0)
            return Task.FromResult<DeliverySchedule?>(null);

        return db.DeliverySchedules.AsNoTracking().SingleOrDefaultAsync(x =>
            x.StoreId == request.StoreId && x.ShippingMethodId == methodId && x.IsActive, ct);
    }

    internal async Task<CheckoutDeliverySelectionDto?> SelectedAsync(CheckoutDraft draft, CancellationToken ct)
    {
        if (!IsSupported || draft.Shipping == null || !draft.DeliveryReservationId.HasValue ||
            !draft.DeliveryReservationVersion.HasValue || !draft.DeliverySlotId.HasValue)
            return null;

        var now = DateTime.UtcNow;
        var selection = await (from reservation in db.DeliveryReservations.AsNoTracking()
                               join slot in db.DeliverySlots on reservation.DeliverySlotId equals slot.Id
                               join schedule in db.DeliverySchedules on slot.DeliveryScheduleId equals schedule.Id
                               where reservation.Id == draft.DeliveryReservationId &&
                                   reservation.Version == draft.DeliveryReservationVersion &&
                                   reservation.OrderGuid == draft.Id && reservation.CustomerId == request.Customer.Id &&
                                   reservation.OrderId == null && reservation.Status == DeliveryReservationStatus.Held &&
                                   reservation.ExpiresAtUtc > now && slot.Id == draft.DeliverySlotId &&
                                   slot.StartUtc > now && slot.AllocatedCount > 0 &&
                                   schedule.StoreId == request.StoreId && schedule.ShippingMethodId == draft.Shipping.Id
                               select new { slot.Id, slot.StartUtc, slot.EndUtc, reservation.ExpiresAtUtc, schedule.TimeZoneId })
            .SingleOrDefaultAsync(ct);

        return selection == null ? null : new(selection.Id, Utc(selection.StartUtc), Utc(selection.EndUtc),
            Utc(selection.ExpiresAtUtc!.Value), selection.TimeZoneId);
    }

    internal async Task<bool> IsCompleteAsync(CheckoutDraft draft, CancellationToken ct)
    {
        if (draft.DeliveryReservationId.HasValue || draft.DeliverySlotId.HasValue)
            return await SelectedAsync(draft, ct) != null;

        return (await PolicyAsync(draft, ct))?.IsSelectionRequired != true;
    }

    internal async Task<CheckoutDeliverySlotsDto> AvailableAsync(CheckoutDraft draft, CancellationToken ct)
    {
        var policy = await PolicyAsync(draft, ct);
        var selected = await SelectedAsync(draft, ct);
        if (policy == null)
            return new(false, false, selected?.TimeZoneId, Array.Empty<DeliveryDayDto>(), selected);

        var windows = await slots.RefreshAsync(request.StoreId, policy.ShippingMethodId, ct);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(policy.TimeZoneId);
        var days = windows.GroupBy(x => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(
                DateTime.SpecifyKind(x.StartUtc, DateTimeKind.Utc), zone)))
            .OrderBy(x => x.Key)
            .Select(g => new DeliveryDayDto(g.Key, g.OrderBy(x => x.StartUtc).Select(x =>
                new DeliverySlotDto(x.Id, Utc(x.StartUtc), Utc(x.EndUtc),
                    x.AllocatedCount < x.Capacity || selected?.DeliverySlotId == x.Id)).ToList()))
            .ToList();

        return new(true, policy.IsSelectionRequired, policy.TimeZoneId, days, selected);
    }

    internal async Task<DeliveryReservation?> TrySelectAsync(CheckoutDraft draft, int slotId, CancellationToken ct)
    {
        var policy = await PolicyAsync(draft, ct);
        if (policy == null)
            return null;

        // All mutating checkout actions hold the same customer/store SQL lock
        // and validate the draft revision. A prior save failure can leave a
        // newer allocation than the serialized draft; resolve it by owned GUID.
        var current = await FindAllocationAsync(draft, ct);
        var now = DateTime.UtcNow;
        if (current?.Status == DeliveryReservationStatus.Confirmed)
            return null;

        if (current?.Status == DeliveryReservationStatus.Held && current.ExpiresAtUtc > now)
        {
            bool valid = await db.DeliverySlots.AnyAsync(x => x.Id == current.DeliverySlotId &&
                x.DeliveryScheduleId == policy.Id && x.StartUtc > now && x.AllocatedCount > 0, ct);
            if (!valid)
                return null;

            if (current.DeliverySlotId == slotId)
                return current;
        }

        // Free this checkout's expired hold before testing the requested slot's
        // capacity, including when it occupied the last place in that slot.
        if (current?.Status == DeliveryReservationStatus.Held && current.ExpiresAtUtc <= now)
        {
            if (!await reservations.TryExpireHoldAsync(request.StoreId, request.Customer.Id, current.Id, current.Version, ct))
            {
                current = await FindAllocationAsync(draft, ct);
                if (current != null && current.Status is not (DeliveryReservationStatus.Released or DeliveryReservationStatus.Expired))
                    return null;
            }
            else
            {
                current = null;
            }
        }

        // Reconcile policy changes before accepting an identifier previously returned by GET.
        var offered = await slots.RefreshAsync(request.StoreId, policy.ShippingMethodId, ct);
        if (!offered.Any(x => x.Id == slotId && x.AllocatedCount < x.Capacity))
            return null;

        if (current?.Status == DeliveryReservationStatus.Held && current.ExpiresAtUtc > now)
            return await reservations.TryReplaceHoldAsync(request.StoreId, request.Customer.Id, policy.ShippingMethodId,
                draft.Id, current.Id, current.Version, slotId, ct);

        return await reservations.TryHoldAsync(request.StoreId, request.Customer.Id, policy.ShippingMethodId,
            draft.Id, slotId, ct);
    }

    private Task<DeliveryReservation?> FindAllocationAsync(CheckoutDraft draft, CancellationToken ct)
        => (from reservation in db.DeliveryReservations.AsNoTracking()
            join slot in db.DeliverySlots on reservation.DeliverySlotId equals slot.Id
            join schedule in db.DeliverySchedules on slot.DeliveryScheduleId equals schedule.Id
            where reservation.OrderGuid == draft.Id && reservation.CustomerId == request.Customer.Id &&
                schedule.StoreId == request.StoreId
            select reservation).SingleOrDefaultAsync(ct);

    internal async Task<bool> ReleaseAsync(CheckoutDraft draft, CancellationToken ct)
    {
        if (!IsSupported)
            return !draft.DeliveryReservationId.HasValue;

        // A draft without a shipping selection cannot have created a hold.
        if (draft.Shipping == null && !draft.DeliveryReservationId.HasValue)
            return true;

        var current = await FindAllocationAsync(draft, ct);
        if (current == null || current.Status is DeliveryReservationStatus.Released or DeliveryReservationStatus.Expired or DeliveryReservationStatus.Confirmed)
            return true;

        if (current.Status != DeliveryReservationStatus.Held)
            return false;

        // Only under the checkout mutation lock and after revision validation.
        // Release the authoritative owned version, including an orphaned hold.
        if (await reservations.TryReleaseHoldAsync(request.StoreId, request.Customer.Id, current.Id, current.Version, ct))
            return true;

        // The expiry task may have won the race. Treat only a terminal
        // unallocated state as success, never a new live hold.
        current = await FindAllocationAsync(draft, ct);
        return current == null || current.Status is DeliveryReservationStatus.Expired or DeliveryReservationStatus.Released;
    }

    internal static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
