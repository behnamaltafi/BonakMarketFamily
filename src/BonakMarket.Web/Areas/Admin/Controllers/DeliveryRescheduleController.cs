using System.Globalization;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Admin.Models.Shipping;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Shipping;
using BonakMarket.Core.Checkout.Shipping.Scheduling;
using BonakMarket.Core.Security;

namespace BonakMarket.Admin.Controllers;

/// <summary>Changes the promised delivery window of an existing native order.</summary>
public class DeliveryRescheduleController(SmartDbContext db, IDeliverySlotService slots,
    IDeliveryReservationService reservations) : AdminController
{
    [Permission(Permissions.Order.Update)]
    public async Task<IActionResult> Edit(int orderId)
    {
        var model = new DeliveryRescheduleModel { OrderId = orderId };
        if (!await PrepareAsync(model, true))
            return NotFound();

        return View(model);
    }

    [HttpPost]
    [Permission(Permissions.Order.Update)]
    public async Task<IActionResult> Edit(DeliveryRescheduleModel model)
    {
        if (!await PrepareAsync(model, false))
            return NotFound();

        if (ModelState.IsValid)
        {
            // Derive the store and administrator identity from trusted server state.
            var storeId = await db.Orders.Where(x => x.Id == model.OrderId).Select(x => x.StoreId)
                .SingleAsync(HttpContext.RequestAborted);
            try
            {
                bool moved = await reservations.TryRescheduleOrderAsync(storeId, model.OrderId, model.Version,
                    model.SlotId, Services.WorkContext.CurrentCustomer.Id, model.Reason, HttpContext.RequestAborted);
                if (moved)
                {
                    NotifySuccess(T("Admin.Orders.DeliveryReschedule.Saved"));
                    return RedirectToAction("Edit", "Order", new { id = model.OrderId });
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException &&
                (ex is DbUpdateConcurrencyException || db.DataProvider.IsTransientException(ex) ||
                 ex is DbUpdateException update && db.DataProvider.IsUniquenessViolationException(update)))
            {
                // A concurrent mutation may have succeeded. Require a fresh read.
            }

            ModelState.AddModelError("", T("Admin.Orders.DeliveryReschedule.Conflict"));
        }

        return View(model);
    }

    private async Task<bool> PrepareAsync(DeliveryRescheduleModel model, bool initializeVersion)
    {
        var ct = HttpContext.RequestAborted;
        var authorizedStoreIds = await Services.StoreMappingService.GetAuthorizedStoreIdsAsync(
            "Customer", Services.WorkContext.CurrentCustomer.Id);

        var order = await db.Orders.AsNoTracking().ApplyCustomerFilter(authorizedStoreIds)
            .SingleOrDefaultAsync(x => x.Id == model.OrderId && x.DeliverySlotId != null &&
                (x.OrderStatusId == (int)OrderStatus.Pending || x.OrderStatusId == (int)OrderStatus.Processing) &&
                x.ShippingStatusId == (int)ShippingStatus.NotYetShipped &&
                !db.Shipments.Any(s => s.OrderId == x.Id && s.ShippedDateUtc != null), ct);

        if (order == null || !order.ScheduledDeliveryStartUtc.HasValue || !order.ScheduledDeliveryEndUtc.HasValue)
            return false;

        var context = await (from reservation in db.DeliveryReservations.AsNoTracking()
                             join slot in db.DeliverySlots on reservation.DeliverySlotId equals slot.Id
                             join schedule in db.DeliverySchedules on slot.DeliveryScheduleId equals schedule.Id
                             where reservation.OrderId == order.Id && reservation.OrderGuid == order.OrderGuid &&
                                 reservation.CustomerId == order.CustomerId && reservation.Status == DeliveryReservationStatus.Confirmed &&
                                 slot.Id == order.DeliverySlotId && schedule.StoreId == order.StoreId
                             select new { reservation.Version, schedule.ShippingMethodId, schedule.TimeZoneId, schedule.Id })
            .SingleOrDefaultAsync(ct);

        if (context == null)
            return false;

        if (initializeVersion)
            model.Version = context.Version;

        model.CurrentWindow = FormatWindow(order.ScheduledDeliveryStartUtc.Value, order.ScheduledDeliveryEndUtc.Value,
            order.ScheduledDeliveryTimeZoneId ?? context.TimeZoneId);

        // Do not write during the POST's validation phase. The GET refreshes the
        // rolling calendar; the core transaction revalidates the submitted slot.
        var windows = initializeVersion
            ? await slots.RefreshAsync(order.StoreId, context.ShippingMethodId, ct)
            : await db.DeliverySlots.AsNoTracking().Where(x => x.DeliveryScheduleId == context.Id &&
                x.IsActive && x.StartUtc > DateTime.UtcNow).OrderBy(x => x.StartUtc).ToListAsync(ct);

        model.Choices = windows.Where(x => x.Id != order.DeliverySlotId && x.IsActive && x.AllocatedCount < x.Capacity)
            .Select(x => new SelectListItem(
                FormatWindow(x.StartUtc, x.EndUtc, context.TimeZoneId) + $" ({x.Capacity - x.AllocatedCount})",
                x.Id.ToString(CultureInfo.InvariantCulture))).ToList();

        return true;
    }

    private static string FormatWindow(DateTime start, DateTime end, string timeZoneId)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var localStart = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(start, DateTimeKind.Utc), zone);
        var localEnd = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(end, DateTimeKind.Utc), zone);
        return $"{localStart:g} – {localEnd:g} ({zone.Id})";
    }
}
