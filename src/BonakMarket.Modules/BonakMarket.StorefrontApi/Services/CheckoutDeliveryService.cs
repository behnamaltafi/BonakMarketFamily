#nullable enable

using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Checkout.Shipping.Scheduling;
using BonakMarket.Core.Data;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Thin authenticated checkout adapter over the native shipping scheduling services.</summary>
public sealed class CheckoutDeliveryService(SmartDbContext db, StorefrontRequestContext request,
    IDeliverySlotService slots, IDeliveryReservationService reservations)
{
    internal Task<DeliverySchedule?> PolicyAsync(CheckoutDraft draft, CancellationToken ct)
    {
        int methodId = draft.Shipping?.Id ?? 0;
        if (methodId <= 0)
            return Task.FromResult<DeliverySchedule?>(null);

        return db.DeliverySchedules.AsNoTracking().SingleOrDefaultAsync(x =>
            x.StoreId == request.StoreId && x.ShippingMethodId == methodId && x.IsActive, ct);
    }

    internal async Task<CheckoutDeliverySelectionDto?> SelectedAsync(CheckoutDraft draft, CancellationToken ct)
    {
        if (draft.Shipping == null || !draft.DeliveryReservationId.HasValue ||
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

        var selection = await SelectedAsync(draft, ct);
        if (selection != null && selection.DeliverySlotId == slotId)
        {
            return await db.DeliveryReservations.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == draft.DeliveryReservationId && x.Version == draft.DeliveryReservationVersion &&
                x.OrderGuid == draft.Id && x.CustomerId == request.Customer.Id &&
                x.Status == DeliveryReservationStatus.Held && x.OrderId == null && x.ExpiresAtUtc > DateTime.UtcNow, ct);
        }

        // Reconcile policy changes before accepting an identifier previously returned by GET.
        var offered = await slots.RefreshAsync(request.StoreId, policy.ShippingMethodId, ct);
        if (!offered.Any(x => x.Id == slotId && x.AllocatedCount < x.Capacity))
            return null;

        if (selection != null)
            return await reservations.TryReplaceHoldAsync(request.StoreId, request.Customer.Id, policy.ShippingMethodId,
                draft.Id, draft.DeliveryReservationId!.Value, draft.DeliveryReservationVersion!.Value, slotId, ct);

        // A previously expired hold must be freed first. Never release a newer version
        // selected by another concurrent request, or an uncertain/confirmed allocation.
        // A retry after a failed draft save can recover the same live hold by
        // stable order GUID and slot. It cannot replace a different unknown hold.
        if ((draft.DeliveryReservationId.HasValue || draft.DeliverySlotId.HasValue) &&
            !await ReleaseAsync(draft, ct))
            return null;

        return await reservations.TryHoldAsync(request.StoreId, request.Customer.Id, policy.ShippingMethodId,
            draft.Id, slotId, ct);
    }

    internal async Task<bool> ReleaseAsync(CheckoutDraft draft, CancellationToken ct)
    {
        var current = await (from reservation in db.DeliveryReservations.AsNoTracking()
                             join slot in db.DeliverySlots on reservation.DeliverySlotId equals slot.Id
                             join schedule in db.DeliverySchedules on slot.DeliveryScheduleId equals schedule.Id
                             where reservation.OrderGuid == draft.Id && reservation.CustomerId == request.Customer.Id &&
                                 schedule.StoreId == request.StoreId
                             select reservation).SingleOrDefaultAsync(ct);

        if (current == null || current.Status is DeliveryReservationStatus.Released or DeliveryReservationStatus.Expired or DeliveryReservationStatus.Confirmed)
            return true;

        if (current.Status != DeliveryReservationStatus.Held ||
            current.Id != draft.DeliveryReservationId || current.Version != draft.DeliveryReservationVersion)
            return false;

        return await reservations.TryReleaseHoldAsync(request.StoreId, request.Customer.Id, current.Id, current.Version, ct);
    }

    internal static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
