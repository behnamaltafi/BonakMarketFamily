using System.Globalization;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Admin.Models.Shipping;
using BonakMarket.Core.Checkout.Shipping;
using BonakMarket.Core.Checkout.Shipping.Scheduling;
using BonakMarket.Core.Security;
using BonakMarket.Core.Stores;
using BonakMarket.Data;
using BonakMarket.Data.Providers;

namespace BonakMarket.Admin.Controllers;

/// <summary>Native shipping administration for per-store delivery calendars.</summary>
public class DeliverySchedulingController(SmartDbContext db, IStoreContext stores, IStoreMappingService storeMappings,
    IDeliveryScheduleConfigurationService schedules, IPermissionService permissions) : AdminController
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

    private async Task<bool> PrepareAsync(DeliveryScheduleEditModel model, bool chooseDefaultStore)
    {
        var method = await db.ShippingMethods.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == model.ShippingMethodId, HttpContext.RequestAborted);
        if (method == null)
            return false;

        var allowed = method.LimitedToStores ? await storeMappings.GetAuthorizedStoreIdsAsync(nameof(ShippingMethod), method.Id) : null;
        var choices = stores.GetAllStores().Where(x => allowed == null || allowed.Contains(x.Id)).ToList();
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
