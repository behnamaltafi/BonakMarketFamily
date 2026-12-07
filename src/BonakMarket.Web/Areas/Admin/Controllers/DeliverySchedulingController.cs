using System.Globalization;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Admin.Models.Shipping;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Shipping;
using BonakMarket.Core.Checkout.Shipping.Scheduling;
using BonakMarket.Core.Security;
using BonakMarket.Core.Stores;
using BonakMarket.Data;
using BonakMarket.Data.Providers;

namespace BonakMarket.Admin.Controllers;

/// <summary>Native shipping administration for per-store delivery calendars.</summary>
public class DeliverySchedulingController(SmartDbContext db, IStoreContext stores, IStoreMappingService storeMappings,
    IDeliveryScheduleConfigurationService schedules, IPermissionService permissions, IDeliverySlotService slots) : AdminController
{
    [Permission(Permissions.Configuration.Shipping.Read)]
    public async Task<IActionResult> Edit(int shippingMethodId, int? storeId)
    {
        var model = new DeliveryScheduleEditModel { ShippingMethodId = shippingMethodId, StoreId = storeId ?? 0 };
        if (!await PrepareAsync(model, true))
            return NotFound();

        var existing = await schedules.GetAsync(model.StoreId, model.ShippingMethodId, HttpContext.RequestAborted);
        if (existing != null)
        {
            model.Version = existing.Version;
            model.IsActive = existing.IsActive;
            model.IsSelectionRequired = existing.IsSelectionRequired;
            model.MinimumLeadTimeMinutes = existing.MinimumLeadTimeMinutes;
            model.MaxBookingDays = existing.MaxBookingDays;
            model.ReservationTimeoutMinutes = existing.ReservationTimeoutMinutes;
            model.TimeZoneId = existing.TimeZoneId;
            model.WeeklyRules = existing.WeeklyRules.Select(x => new DeliveryWeeklyRuleModel
            {
                DayOfWeek = x.DayOfWeek, StartTime = FormatTime(x.StartMinute),
                EndTime = FormatTime(x.EndMinute), Capacity = x.Capacity
            }).ToList();
            model.Exceptions = existing.Exceptions.Select(x => new DeliveryExceptionModel
            {
                Date = x.Date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local), IsClosed = x.IsClosed,
                StartTime = FormatTime(x.StartMinute), EndTime = FormatTime(x.EndMinute), Capacity = x.Capacity
            }).ToList();
        }

        return View(model);
    }

    [HttpPost]
    [Permission(Permissions.Configuration.Shipping.Update)]
    public async Task<IActionResult> Edit(DeliveryScheduleEditModel model, string command)
    {
        if (!await PrepareAsync(model, false))
            return NotFound();

        // Editing form rows is not a database write.
        if (command == "add-weekly" && model.WeeklyRules.Count < 168)
            model.WeeklyRules.Add(new DeliveryWeeklyRuleModel());
        else if (command == "add-exception" && model.Exceptions.Count < 730)
            model.Exceptions.Add(new DeliveryExceptionModel { Date = DateTime.Today });
        else if (TryRemove(command, "remove-weekly:", model.WeeklyRules) ||
            TryRemove(command, "remove-exception:", model.Exceptions))
        {
        }
        else if (command == "save")
        {
            var existing = await schedules.GetAsync(model.StoreId, model.ShippingMethodId, HttpContext.RequestAborted);
            if (existing == null && !await permissions.AuthorizeAsync(Permissions.Configuration.Shipping.Create))
                return Forbid();

            if ((existing?.IsActive ?? false) != model.IsActive &&
                !await permissions.AuthorizeAsync(Permissions.Configuration.Shipping.Activate))
                return Forbid();

            // Scheduling currently requires relational SQL Server verification;
            // it is independent of which native payment providers are released.
            if (model.IsActive && db.DataProvider.ProviderType != DbSystemType.SqlServer)
                ModelState.AddModelError("", T("Admin.Configuration.Shipping.Scheduling.SqlServerRequired"));

            if (ModelState.IsValid)
            {
                try
                {
                    var weekly = model.WeeklyRules.Select(x => new DeliveryWeeklyWindow(x.DayOfWeek,
                        ParseTime(x.StartTime), ParseTime(x.EndTime), x.Capacity)).ToList();
                    var exceptions = model.Exceptions.Select(x => new DeliveryDateWindow(
                        DateOnly.FromDateTime(x.Date.Value), x.IsClosed,
                        x.IsClosed ? 0 : ParseTime(x.StartTime), x.IsClosed ? 0 : ParseTime(x.EndTime),
                        x.IsClosed ? 0 : x.Capacity)).ToList();

                    bool saved = await schedules.SaveAsync(new DeliveryScheduleConfiguration(model.StoreId,
                        model.ShippingMethodId, model.Version, model.IsActive, model.IsSelectionRequired,
                        model.MinimumLeadTimeMinutes, model.MaxBookingDays, model.ReservationTimeoutMinutes,
                        model.TimeZoneId, weekly, exceptions), HttpContext.RequestAborted);

                    if (saved)
                    {
                        NotifySuccess(T("Admin.Configuration.Shipping.Scheduling.Saved"));
                        return RedirectToAction(nameof(Edit), new { shippingMethodId = model.ShippingMethodId, storeId = model.StoreId });
                    }

                    ModelState.AddModelError("", T("Admin.Configuration.Shipping.Scheduling.Conflict"));
                }
                catch (Exception ex) when (ex is ArgumentException or TimeZoneNotFoundException or InvalidTimeZoneException or FormatException)
                {
                    ModelState.AddModelError("", T("Admin.Configuration.Shipping.Scheduling.Invalid"));
                }
                catch (DbUpdateConcurrencyException)
                {
                    ModelState.AddModelError("", T("Admin.Configuration.Shipping.Scheduling.Conflict"));
                }
                catch (Exception ex) when (ex is not OperationCanceledException &&
                    (db.DataProvider.IsTransientException(ex) ||
                     ex is DbUpdateException update && db.DataProvider.IsUniquenessViolationException(update)))
                {
                    ModelState.AddModelError("", T("Admin.Configuration.Shipping.Scheduling.Conflict"));
                }
            }

            return View(model);
        }

        ModelState.Clear();
        return View(model);
    }

    /// <summary>Shows capacity for a local calendar day of a native store/method schedule.</summary>
    [Permission(Permissions.Configuration.Shipping.Read)]
    public async Task<IActionResult> Calendar(int shippingMethodId, int storeId, DateTime? date)
    {
        var schedule = await FindOperationalScheduleAsync(storeId, shippingMethodId);
        if (schedule == null)
            return NotFound();

        var ct = HttpContext.RequestAborted;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(schedule.TimeZoneId);
        var localDay = (date ?? TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone)).Date;
        if (localDay.Year is < 1900 or > 9998)
            return BadRequest();

        var startUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDay, DateTimeKind.Unspecified), zone);
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDay.AddDays(1), DateTimeKind.Unspecified), zone);

        // Refresh on an explicit calendar visit; historical slots are retained.
        if (schedule.IsActive)
            await slots.RefreshAsync(storeId, shippingMethodId, ct);

        var rows = await db.DeliverySlots.AsNoTracking().Where(x => x.DeliveryScheduleId == schedule.Id &&
            x.StartUtc >= startUtc && x.StartUtc < endUtc).OrderBy(x => x.StartUtc).ThenBy(x => x.Id).ToListAsync(ct);

        return View(new DeliveryCalendarAdminModel
        {
            StoreId = storeId, ShippingMethodId = shippingMethodId, Date = localDay,
            TimeZoneId = schedule.TimeZoneId, Slots = rows,
            CanReadOrders = await permissions.AuthorizeAsync(Permissions.Order.Read)
        });
    }

    /// <summary>Lists versioned reservations scoped to the authorized store and shipping method.</summary>
    [Permission(Permissions.Order.Read)]
    public async Task<IActionResult> Reservations(int shippingMethodId, int storeId, int? slotId,
        DeliveryReservationStatus? status, int? orderId, int page = 1)
    {
        if (!await permissions.AuthorizeAsync(Permissions.Configuration.Shipping.Read))
            return Forbid();

        var schedule = await FindOperationalScheduleAsync(storeId, shippingMethodId);
        if (schedule == null)
            return NotFound();

        if (status.HasValue && !Enum.IsDefined(status.Value))
            return BadRequest();

        var ct = HttpContext.RequestAborted;
        if (slotId.HasValue && !await db.DeliverySlots.AnyAsync(x =>
            x.Id == slotId && x.DeliveryScheduleId == schedule.Id, ct))
            return NotFound();

        var query = from reservation in db.DeliveryReservations.AsNoTracking()
                    join slot in db.DeliverySlots.AsNoTracking() on reservation.DeliverySlotId equals slot.Id
                    where slot.DeliveryScheduleId == schedule.Id
                    select new DeliveryReservationRowModel
                    {
                        Id = reservation.Id, SlotId = slot.Id, OrderId = reservation.OrderId,
                        CustomerId = reservation.CustomerId, Status = reservation.Status,
                        StartUtc = slot.StartUtc, EndUtc = slot.EndUtc,
                        CreatedOnUtc = reservation.CreatedOnUtc, ExpiresAtUtc = reservation.ExpiresAtUtc,
                        OrderIsVisible = reservation.OrderId.HasValue && db.Orders.Any(o => o.Id == reservation.OrderId && o.StoreId == storeId)
                    };

        if (slotId.HasValue)
            query = query.Where(x => x.SlotId == slotId);
        if (status.HasValue)
            query = query.Where(x => x.Status == status);
        if (orderId.HasValue)
            query = query.Where(x => x.OrderId == orderId);

        var rows = await query.OrderByDescending(x => x.StartUtc).ThenByDescending(x => x.Id)
            .ToPagedList(Math.Clamp(page, 1, 100000) - 1, 50).LoadAsync(cancelToken: ct);

        return View(new DeliveryReservationsAdminModel
        {
            StoreId = storeId, ShippingMethodId = shippingMethodId, SlotId = slotId,
            Status = status, OrderId = orderId, TimeZoneId = schedule.TimeZoneId, Rows = rows
        });
    }

    private async Task<DeliverySchedule> FindOperationalScheduleAsync(int storeId, int shippingMethodId)
    {
        // Reuse the native order-grid customer/store authorization rule.
        var authorizedStoreIds = await storeMappings.GetAuthorizedStoreIdsAsync(
            "Customer", Services.WorkContext.CurrentCustomer.Id);
        if (authorizedStoreIds != null && authorizedStoreIds.Length > 0 && !authorizedStoreIds.Contains(storeId))
            return null;

        var ct = HttpContext.RequestAborted;
        var method = await db.ShippingMethods.AsNoTracking().SingleOrDefaultAsync(x => x.Id == shippingMethodId, ct);
        if (method == null || !stores.GetAllStores().Any(x => x.Id == storeId) ||
            method.LimitedToStores && !await storeMappings.AuthorizeAsync(nameof(ShippingMethod), shippingMethodId, storeId))
            return null;

        return await db.DeliverySchedules.AsNoTracking().SingleOrDefaultAsync(x =>
            x.StoreId == storeId && x.ShippingMethodId == shippingMethodId, ct);
    }

    private async Task<bool> PrepareAsync(DeliveryScheduleEditModel model, bool chooseDefaultStore)
    {
        var method = await db.ShippingMethods.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == model.ShippingMethodId, HttpContext.RequestAborted);
        if (method == null)
            return false;

        var allowed = method.LimitedToStores ? await storeMappings.GetAuthorizedStoreIdsAsync(nameof(ShippingMethod), method.Id) : null;
        var authorized = await storeMappings.GetAuthorizedStoreIdsAsync(
            "Customer", Services.WorkContext.CurrentCustomer.Id);
        var choices = stores.GetAllStores().Where(x =>
            (allowed == null || allowed.Contains(x.Id)) &&
            (authorized.Length == 0 || authorized.Contains(x.Id))).ToList();
        if (chooseDefaultStore && model.StoreId == 0)
            model.StoreId = choices.FirstOrDefault()?.Id ?? 0;

        if (!choices.Any(x => x.Id == model.StoreId))
            return false;

        model.MethodName = method.Name;
        model.StoreChoices = choices.Select(x => new SelectListItem(x.Name, x.Id.ToString(CultureInfo.InvariantCulture),
            x.Id == model.StoreId)).ToList();

        var now = DateTime.UtcNow;
        model.Slots = await (from slot in db.DeliverySlots.AsNoTracking()
                             join schedule in db.DeliverySchedules on slot.DeliveryScheduleId equals schedule.Id
                             where schedule.StoreId == model.StoreId && schedule.ShippingMethodId == model.ShippingMethodId &&
                                 slot.EndUtc > now
                             orderby slot.StartUtc
                             select slot).Take(100).ToListAsync(HttpContext.RequestAborted);

        return true;
    }

    private static bool TryRemove<T>(string command, string prefix, List<T> rows)
    {
        if (command == null || !command.StartsWith(prefix, StringComparison.Ordinal) ||
            !int.TryParse(command[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out int index) ||
            index < 0 || index >= rows.Count)
            return false;

        rows.RemoveAt(index);
        return true;
    }

    private static string FormatTime(int minute) => $"{minute / 60:00}:{minute % 60:00}";

    private static int ParseTime(string value)
    {
        if (value == "24:00")
            return 1440;

        if (!TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            throw new FormatException("Invalid local time.");

        return time.Hour * 60 + time.Minute;
    }
}
