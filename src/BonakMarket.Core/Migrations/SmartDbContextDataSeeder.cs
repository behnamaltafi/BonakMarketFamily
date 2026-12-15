using System.Text.Json;
using BonakMarket.Core.Catalog;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Theming;
using BonakMarket.Data.Migrations;
using BonakMarket.Json;
using BonakMarket.Utilities;

namespace BonakMarket.Core.Data.Migrations;

public class SmartDbContextDataSeeder : IDataSeeder<SmartDbContext>
{
    public DataSeederStage Stage => DataSeederStage.Early;
    public bool AbortOnFailure => false;

    public async Task SeedAsync(SmartDbContext context, CancellationToken cancelToken = default)
    {
        await context.MigrateLocaleResourcesAsync(MigrateLocaleResources);
        await MigrateSettingsAsync(context, cancelToken);
        await MigrateMessageTemplatesAsync(context, cancelToken);
    }

    public async Task MigrateSettingsAsync(SmartDbContext context, CancellationToken cancelToken = default)
    {
        await context.MigrateSettingsAsync(builder =>
        {
            builder.Add(TypeHelper.NameOf<ThemeSettings>(x => x.KeepSassCompilerInMemory, true), "False");
        });

        var settings = context.Set<Setting>();
        const string oldName1 = "TaxSettings.ShowLegalHintsInProductDetails";
        const string oldName2 = "TaxSettings.ShowLegalHintsInProductList";

        var oldSettings = await settings
            .Where(x => x.Name == oldName1 || x.Name == oldName2)
            .ToListAsync(cancelToken);
        var oldSettings1 = oldSettings.Where(x => x.Name == oldName1).ToList();
        var oldSettings2 = oldSettings.Where(x => x.Name == oldName2).ToList();

        await MigrateLegalInfo(oldSettings1, TypeHelper.NameOf<CatalogSettings>(x => x.LegalInfoInProductDetail, true));
        await MigrateLegalInfo(oldSettings2, TypeHelper.NameOf<CatalogSettings>(x => x.LegalInfoInLists, true));

        if (oldSettings1.Count > 0 || oldSettings2.Count > 0)
        {
            await context.SaveChangesAsync(cancelToken);
        }

        await context.Settings
            .Where(x => x.Name == "OrderSettings.ReturnRequestReasons" || x.Name == "OrderSettings.ReturnRequestActions")
            .Where(x => x.Value != null && x.Value.Trim() != "" && !x.Value.TrimStart().StartsWith("["))
            .ForEachAsync(x => x.Value = JsonSerializer.Serialize(x.Value.SplitSafe(','), SmartJsonOptions.Default), cancelToken);
        await context.LocalizedProperties
            .Where(x => x.LocaleKeyGroup == "OrderSettings" && (x.LocaleKey == "ReturnRequestReasons" || x.LocaleKey == "ReturnRequestActions"))
            .Where(x => x.LocaleValue != null && x.LocaleValue.Trim() != "" && !x.LocaleValue.TrimStart().StartsWith("["))
            .ForEachAsync(x => x.LocaleValue = JsonSerializer.Serialize(x.LocaleValue.SplitSafe(','), SmartJsonOptions.Default), cancelToken);
        await context.SaveChangesAsync(cancelToken);

        async Task MigrateLegalInfo(List<Setting> oldSettings, string newName)
        {
            if (oldSettings.Count == 0)
            {
                return;
            }

            var storeIds = oldSettings.ToDistinctArray(x => x.StoreId);
            var existingNewSettings = await settings
                .Where(x => x.Name == newName && storeIds.Contains(x.StoreId))
                .Select(x => x.StoreId)
                .ToListAsync(cancelToken);

            foreach (var oldSetting in oldSettings.Where(x => !existingNewSettings.Contains(x.StoreId)))
            {
                settings.Add(new()
                {
                    Name = newName,
                    StoreId = oldSetting.StoreId,
                    Value = (oldSetting.Value.Convert<bool>() ? ProductLegalInfo.All : ProductLegalInfo.None).Convert(string.Empty)
                });
            }

            settings.RemoveRange(oldSettings);
        }
    }

    public async Task MigrateMessageTemplatesAsync(SmartDbContext context, CancellationToken cancelToken = default)
    {
        var save = false;
        var withdrawalTemplates = await context.MessageTemplates
            .Where(x => x.Name == "Withdrawal.CustomerNotification" || x.Name == "Withdrawal.MerchantNotification" || x.Name == "Withdrawal.ProceedLink")
            .ToListAsync(cancelToken);

        foreach (var template in withdrawalTemplates)
        {
            var modelNames = template.ModelTypes.SplitSafe(',').Distinct().ToArray();
            if (!modelNames.Contains("Order"))
            {
                template.ModelTypes = template.ModelTypes.Grow("Order", ", ");
                save = true;
            }
        }

        if (save)
        {
            await context.SaveChangesAsync(cancelToken);
        }
    }

    public void MigrateLocaleResources(LocaleResourcesBuilder builder)
    {
        builder.AddOrUpdate("Permissions.DisplayName.Feedback").Value("Customer feedback").Value("fa", "درخواست‌های مشتریان");
        builder.AddOrUpdate("Admin.CustomerFeedback.Title").Value("Customer feedback").Value("fa", "درخواست‌های مشتریان");
        builder.AddOrUpdate("Admin.CustomerFeedback.All").Value("All").Value("fa", "همه");
        builder.AddOrUpdate("Admin.CustomerFeedback.Filter").Value("Filter").Value("fa", "فیلتر");
        builder.AddOrUpdate("Admin.CustomerFeedback.Empty").Value("No conversations found.").Value("fa", "درخواستی یافت نشد.");
        builder.AddOrUpdate("Admin.CustomerFeedback.Previous").Value("Previous").Value("fa", "قبلی");
        builder.AddOrUpdate("Admin.CustomerFeedback.Next").Value("Next").Value("fa", "بعدی");
        builder.AddOrUpdate("Admin.CustomerFeedback.Staff").Value("Support").Value("fa", "پشتیبانی");
        builder.AddOrUpdate("Admin.CustomerFeedback.Customer").Value("Customer").Value("fa", "مشتری");
        builder.AddOrUpdate("Admin.CustomerFeedback.Reply").Value("Send reply").Value("fa", "ارسال پاسخ");
        builder.AddOrUpdate("Admin.CustomerFeedback.Close").Value("Close").Value("fa", "بستن");
        builder.AddOrUpdate("Admin.CustomerFeedback.Reopen").Value("Reopen").Value("fa", "بازگشایی");
        builder.AddOrUpdate("Admin.CustomerFeedback.Status.PendingAdmin").Value("Waiting for support").Value("fa", "در انتظار پاسخ پشتیبانی");
        builder.AddOrUpdate("Admin.CustomerFeedback.Status.PendingCustomer").Value("Waiting for customer").Value("fa", "در انتظار پاسخ مشتری");
        builder.AddOrUpdate("Admin.CustomerFeedback.Status.Closed").Value("Closed").Value("fa", "بسته شده");
        builder.AddOrUpdate("Admin.CustomerFeedback.Type.Suggestion").Value("Suggestion").Value("fa", "پیشنهاد");
        builder.AddOrUpdate("Admin.CustomerFeedback.Type.Complaint").Value("Complaint").Value("fa", "شکایت");
        builder.AddOrUpdate("Admin.CustomerFeedback.Type.OrderIssue").Value("Order issue").Value("fa", "مشکل سفارش");
        builder.AddOrUpdate("Admin.CustomerFeedback.Type.PaymentIssue").Value("Payment issue").Value("fa", "مشکل پرداخت");
        builder.AddOrUpdate("Admin.CustomerFeedback.Type.DeliveryIssue").Value("Delivery issue").Value("fa", "مشکل ارسال");
        builder.AddOrUpdate("Admin.CustomerFeedback.Type.General").Value("General").Value("fa", "سایر موارد");
        builder.AddOrUpdate("Admin.CustomerFeedback.Error.InvalidInput").Value("Check the message and try again.").Value("fa", "متن پیام را بررسی کنید.");
        builder.AddOrUpdate("Admin.CustomerFeedback.Error.Conflict").Value("The conversation changed. Reload and retry.").Value("fa", "مکالمه تغییر کرده است. دوباره بررسی کنید.");
        builder.AddOrUpdate("Admin.CustomerFeedback.Error.Closed").Value("Reopen the conversation before replying.").Value("fa", "قبل از پاسخ، درخواست را بازگشایی کنید.");
        builder.AddOrUpdate("Admin.CustomerFeedback.Fields.Id").Value("Ticket ID").Value("fa", "شناسه درخواست")
            .Hint("Ticket ID.").Hint("fa", "شناسه درخواست.");
        builder.AddOrUpdate("Admin.CustomerFeedback.Fields.CustomerId").Value("Customer ID").Value("fa", "شناسه مشتری")
            .Hint("Customer ID.").Hint("fa", "شناسه مشتری.");
        builder.AddOrUpdate("Admin.CustomerFeedback.Fields.StoreId").Value("Store ID").Value("fa", "شناسه فروشگاه")
            .Hint("Store ID.").Hint("fa", "شناسه فروشگاه.");
        builder.AddOrUpdate("Admin.CustomerFeedback.Fields.OrderId").Value("Order ID").Value("fa", "شناسه سفارش")
            .Hint("Order ID.").Hint("fa", "شناسه سفارش.");
        builder.AddOrUpdate("Admin.CustomerFeedback.Fields.Subject").Value("Subject").Value("fa", "موضوع")
            .Hint("Subject.").Hint("fa", "موضوع.");
        builder.AddOrUpdate("Admin.CustomerFeedback.Fields.Type").Value("Type").Value("fa", "نوع")
            .Hint("Type.").Hint("fa", "نوع.");
        builder.AddOrUpdate("Admin.CustomerFeedback.Fields.Status").Value("Status").Value("fa", "وضعیت")
            .Hint("Status.").Hint("fa", "وضعیت.");
        builder.AddOrUpdate("Admin.CustomerFeedback.Fields.Revision").Value("Revision").Value("fa", "نسخه")
            .Hint("Revision.").Hint("fa", "نسخه.");
        builder.AddOrUpdate("Admin.CustomerFeedback.Fields.UpdatedOn").Value("Last updated").Value("fa", "آخرین تغییر")
            .Hint("Last updated.").Hint("fa", "آخرین تغییر.");
        builder.AddOrUpdate("Admin.CustomerFeedback.Fields.SenderId").Value("Sender ID").Value("fa", "شناسه فرستنده")
            .Hint("Sender ID.").Hint("fa", "شناسه فرستنده.");
        builder.AddOrUpdate("Admin.CustomerFeedback.Fields.IsStaff").Value("Support message").Value("fa", "پیام پشتیبانی")
            .Hint("Support message.").Hint("fa", "پیام پشتیبانی.");
        builder.AddOrUpdate("Admin.CustomerFeedback.Fields.Message").Value("Message").Value("fa", "متن پیام")
            .Hint("Message.").Hint("fa", "متن پیام.");
        builder.AddOrUpdate("Admin.CustomerFeedback.Fields.CreatedOn").Value("Created on").Value("fa", "زمان ثبت")
            .Hint("Created on.").Hint("fa", "زمان ثبت.");

        builder.AddOrUpdate("Admin.Configuration.Languages.GermanNotSupported")
            .Value("German is no longer a supported application language.")
            .Value("fa", "زبان آلمانی دیگر در این سامانه پشتیبانی نمی‌شود.");

        builder.AddOrUpdate("Admin.Configuration.Countries.Cities")
            .Value("Cities")
            .Value("fa", "شهرها");
        builder.AddOrUpdate("Admin.Configuration.Countries.Cities.Name").Value("City name").Value("fa", "نام شهر")
            .Hint("Name displayed when selecting an address city.").Hint("fa", "نام شهر برای انتخاب در نشانی مشتری.");
        builder.AddOrUpdate("Admin.Configuration.Countries.Cities.Invalid").Value("Enter a unique city name and a valid display order.").Value("fa", "نام یکتای شهر و ترتیب نمایش معتبر را وارد کنید.");
        builder.AddOrUpdate("Admin.Configuration.Countries.Cities.InUse").Value("The city is in use. Unpublish it instead.").Value("fa", "این شهر در حال استفاده است. به‌جای حذف، آن را از حالت انتشار خارج کنید.");
        builder.AddOrUpdate("Admin.Configuration.Countries.Cities.ProvinceInUse").Value("The province is associated with cities or addresses.").Value("fa", "این استان به شهرها یا نشانی‌ها مرتبط است.");
        builder.AddOrUpdate("Admin.Address.Coordinates").Value("Coordinates").Value("fa", "مختصات جغرافیایی");

        builder.AddOrUpdate("Checkout.DeliverySlotRequired").Value("Select a delivery time window.")
            .Value("fa", "بازه زمانی تحویل سفارش را انتخاب کنید.");
        builder.AddOrUpdate("Checkout.DeliverySlotUnavailable").Value("The selected delivery time is no longer available. Select another window.")
            .Value("fa", "بازه زمانی انتخاب‌شده دیگر معتبر نیست. بازه دیگری را انتخاب کنید.");

        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Fields.IsActive").Value("Enable delivery scheduling").Value("fa", "فعال‌سازی زمان‌بندی تحویل")
            .Hint("Offer bookable windows for this method and store.").Hint("fa", "بازه‌های قابل رزرو برای این روش و فروشگاه ارائه شود.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Fields.IsSelectionRequired").Value("Require a delivery window").Value("fa", "الزام انتخاب بازه تحویل")
            .Hint("Require the customer to select a window before checkout confirmation.").Hint("fa", "مشتری قبل از تأیید سفارش باید بازه تحویل را انتخاب کند.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Fields.MinimumLeadTimeMinutes").Value("Preparation time (minutes)").Value("fa", "حداقل زمان آماده‌سازی (دقیقه)")
            .Hint("Earliest allowed start relative to now.").Hint("fa", "حداقل فاصله زمانی شروع بازه تا زمان فعلی.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Fields.MaxBookingDays").Value("Booking horizon (days)").Value("fa", "حداکثر روزهای قابل رزرو")
            .Hint("Includes today's local calendar date; 1–90 days.").Hint("fa", "شامل امروز؛ بین ۱ تا ۹۰ روز.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Fields.ReservationTimeoutMinutes").Value("Hold expiration (minutes)").Value("fa", "مهلت رزرو موقت (دقیقه)")
            .Hint("Capacity is held until checkout or this timeout.").Hint("fa", "ظرفیت تا ثبت سفارش یا پایان این مهلت نگهداری می‌شود.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Fields.TimeZoneId").Value("Store time zone").Value("fa", "منطقه زمانی فروشگاه")
            .Hint("Use a system time zone identifier such as Asia/Tehran.").Hint("fa", "شناسه منطقه زمانی مانند Asia/Tehran را وارد کنید.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Fields.WeeklyRules").Value("Weekly delivery windows").Value("fa", "برنامه هفتگی ارسال")
            .Hint("Add non-overlapping local windows. Use HH:mm; 24:00 is allowed only as the end.").Hint("fa", "بازه‌های بدون هم‌پوشانی تعریف کنید. ساعت به شکل HH:mm و پایان روز به شکل 24:00 وارد شود.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Fields.Exceptions").Value("Date exceptions").Value("fa", "تعطیلات و استثناها")
            .Hint("A closure closes the whole day. Replacement windows override the entire weekly plan for that date.").Hint("fa", "تعطیلی کل روز را می‌بندد؛ بازه‌های جایگزین برنامه هفتگی همان تاریخ را جایگزین می‌کنند.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Fields.DayOfWeek").Value("Day of week").Value("fa", "روز هفته")
            .Hint("Local weekday of this window.").Hint("fa", "روز هفته بر اساس زمان محلی فروشگاه.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Fields.StartTime").Value("Start time").Value("fa", "زمان شروع")
            .Hint("Local start in HH:mm format.").Hint("fa", "ساعت شروع محلی به شکل HH:mm.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Fields.EndTime").Value("End time").Value("fa", "زمان پایان")
            .Hint("Exclusive local end; 24:00 is accepted.").Hint("fa", "ساعت پایان محلی؛ 24:00 مجاز است.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Fields.Capacity").Value("Order capacity").Value("fa", "ظرفیت سفارش")
            .Hint("Maximum number of orders for the window.").Hint("fa", "حداکثر تعداد سفارش در این بازه.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Fields.Date").Value("Local date").Value("fa", "تاریخ")
            .Hint("Local calendar date of the exception.").Hint("fa", "تاریخ محلی استثنا.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Fields.IsClosed").Value("Closed all day").Value("fa", "تعطیلی کل روز")
            .Hint("Ignore time and capacity fields when checked.").Hint("fa", "در صورت انتخاب، ساعت و ظرفیت نادیده گرفته می‌شود.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Title").Value("Delivery scheduling").Value("fa", "زمان‌بندی تحویل");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Store").Value("Store").Value("fa", "فروشگاه");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.OpenStore").Value("Open store schedule").Value("fa", "نمایش برنامه فروشگاه");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.AddWindow").Value("Add window").Value("fa", "افزودن بازه");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.AddException").Value("Add exception").Value("fa", "افزودن استثنا");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.ReleaseNotice").Value("Scheduling is supported by Storefront checkout. Before requiring a window, ensure every enabled checkout channel supports selection. Native payment release rules remain unchanged.").Value("fa", "زمان‌بندی در فرایند خرید Storefront پشتیبانی می‌شود. پیش از اجباری‌کردن بازه، از پشتیبانی تمام مسیرهای فعال خرید اطمینان حاصل کنید. محدودیت‌های پرداخت بدون تغییر باقی می‌مانند.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.SqlServerRequired").Value("Delivery scheduling currently requires SQL Server.").Value("fa", "زمان‌بندی تحویل در حال حاضر به SQL Server نیاز دارد.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Saved").Value("Delivery schedule saved.").Value("fa", "برنامه زمان‌بندی تحویل ذخیره شد.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Conflict").Value("The configuration changed. Reload the page before saving again.").Value("fa", "تنظیمات تغییر کرده است. قبل از ذخیره مجدد صفحه را بازخوانی کنید.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Invalid").Value("Check the time zone, window times, overlaps, capacity and date exceptions. A time zone cannot change while future allocations exist.").Value("fa", "منطقه زمانی، ساعت‌ها، هم‌پوشانی، ظرفیت و استثناهای تاریخ را بررسی کنید. تغییر منطقه زمانی با وجود رزرو آینده مجاز نیست.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.UpcomingSlots").Value("Upcoming delivery windows").Value("fa", "بازه‌های آینده تحویل");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.UpcomingSlotsHint").Value("Up to 100 upcoming persisted windows. Existing reservations are preserved when the schedule changes.").Value("fa", "حداکثر ۱۰۰ بازه آینده ذخیره‌شده؛ هنگام تغییر برنامه رزروهای موجود حفظ می‌شوند.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Allocated").Value("Allocated").Value("fa", "تخصیص‌یافته");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Remaining").Value("Remaining").Value("fa", "باقی‌مانده");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Active").Value("Active").Value("fa", "فعال");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Inactive").Value("Inactive").Value("fa", "غیرفعال");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.MethodInUse").Value("The shipping method has a delivery schedule. Disable the schedule instead of deleting its history.").Value("fa", "این روش ارسال دارای برنامه زمان‌بندی است؛ برای حفظ سوابق، برنامه را غیرفعال کنید.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Days.Saturday").Value("Saturday").Value("fa", "شنبه");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Days.Sunday").Value("Sunday").Value("fa", "یکشنبه");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Days.Monday").Value("Monday").Value("fa", "دوشنبه");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Days.Tuesday").Value("Tuesday").Value("fa", "سه‌شنبه");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Days.Wednesday").Value("Wednesday").Value("fa", "چهارشنبه");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Days.Thursday").Value("Thursday").Value("fa", "پنجشنبه");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Days.Friday").Value("Friday").Value("fa", "جمعه");

        builder.AddOrUpdate("Admin.Orders.Fields.ScheduledDeliveryWindow").Value("Scheduled delivery window")
            .Value("fa", "بازه برنامه‌ریزی‌شده تحویل")
            .Hint("The promised delivery window captured when the order was placed, not the actual delivery date.")
            .Hint("fa", "بازه تحویل توافق‌شده هنگام ثبت سفارش، نه زمان تحویل واقعی.");

        builder.AddOrUpdate("Admin.Orders.DeliveryReschedule.Title").Value("Change delivery window").Value("fa", "تغییر بازه تحویل");
        builder.AddOrUpdate("Admin.Orders.DeliveryReschedule.CurrentWindow").Value("Current delivery window").Value("fa", "بازه فعلی تحویل");
        builder.AddOrUpdate("Admin.Orders.DeliveryReschedule.NewWindow").Value("New delivery window (remaining capacity)").Value("fa", "بازه جدید تحویل (ظرفیت باقی‌مانده)")
            .Hint("Select an available window for the original shipping method.").Hint("fa", "یک بازه آزاد برای روش ارسال اصلی انتخاب کنید.");
        builder.AddOrUpdate("Admin.Orders.DeliveryReschedule.Reason").Value("Reason for change").Value("fa", "دلیل تغییر")
            .Hint("Recorded in the internal order notes.").Hint("fa", "در تاریخچه داخلی سفارش ثبت می‌شود.");
        builder.AddOrUpdate("Admin.Orders.DeliveryReschedule.NoWindows").Value("No other delivery windows are available.").Value("fa", "بازه تحویل دیگری در دسترس نیست.");
        builder.AddOrUpdate("Admin.Orders.DeliveryReschedule.SelectWindow").Value("Select a window").Value("fa", "انتخاب بازه");
        builder.AddOrUpdate("Admin.Orders.DeliveryReschedule.Saved").Value("Delivery window changed.").Value("fa", "بازه تحویل تغییر کرد.");
        builder.AddOrUpdate("Admin.Orders.DeliveryReschedule.Conflict").Value("The order or capacity changed. Reload the page and select again.").Value("fa", "وضعیت سفارش یا ظرفیت تغییر کرده است. صفحه را بازخوانی و دوباره انتخاب کنید.");
        builder.AddOrUpdate("Admin.Orders.DeliveryReschedule.Note").Value("Delivery window changed by administrator #{0}: {1} – {2} to {3} – {4} (UTC). Reason: {5}").Value("fa", "بازه تحویل توسط مدیر شماره {0} از {1} – {2} به {3} – {4} (UTC) تغییر کرد. دلیل: {5}");

        builder.AddOrUpdate("Admin.Orders.List.DeliveryStartDate").Value("Delivery from date").Value("fa", "از تاریخ تحویل")
            .Hint("First local date of the promised delivery start.").Hint("fa", "اولین تاریخ محلی شروع بازه تحویل.");
        builder.AddOrUpdate("Admin.Orders.List.DeliveryEndDate").Value("Delivery to date").Value("fa", "تا تاریخ تحویل")
            .Hint("Last local date of the promised delivery start (inclusive).").Hint("fa", "آخرین تاریخ محلی شروع بازه تحویل (شامل همان روز).");
        builder.AddOrUpdate("Admin.Orders.List.DeliverySlotId").Value("Delivery window ID").Value("fa", "شناسه بازه تحویل")
            .Hint("Filter using the identifier from the delivery calendar.").Hint("fa", "فیلتر براساس شناسه بازه در تقویم ارسال.");
        builder.AddOrUpdate("Admin.Orders.List.DeliveryDateHint").Value("Filters by the scheduled start date in your admin time zone.").Value("fa", "فیلتر براساس تاریخ شروع بازه تحویل در منطقه زمانی مدیر.");

        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Calendar").Value("Delivery calendar").Value("fa", "تقویم ارسال");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.Reservations").Value("Delivery reservations").Value("fa", "رزروهای تحویل");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.PreviousDay").Value("Previous day").Value("fa", "روز قبل");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.NextDay").Value("Next day").Value("fa", "روز بعد");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.NoSlots").Value("No delivery windows for this day.").Value("fa", "بازه تحویلی برای این روز وجود ندارد.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.OrderId").Value("Order ID").Value("fa", "شناسه سفارش")
            .Hint("Filter reservations by the native order identifier.").Hint("fa", "فیلتر رزروها براساس شناسه سفارش.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.ReservationStatus").Value("Reservation status").Value("fa", "وضعیت رزرو")
            .Hint("Filter by the current allocation state.").Hint("fa", "فیلتر براساس وضعیت فعلی رزرو.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.ReservationCount").Value("Reservations").Value("fa", "تعداد رزروها");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.ExpiresAt").Value("Expires at").Value("fa", "انقضای رزرو")
            .Hint("Expiration of an unconfirmed hold.").Hint("fa", "زمان انقضای رزرو موقت.");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.ReservationStatus.Held").Value("Held").Value("fa", "رزرو موقت");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.ReservationStatus.Confirmed").Value("Confirmed").Value("fa", "قطعی");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.ReservationStatus.Released").Value("Released").Value("fa", "آزادشده");
        builder.AddOrUpdate("Admin.Configuration.Shipping.Scheduling.ReservationStatus.Expired").Value("Expired").Value("fa", "منقضی");

        MigrateThemeResources(builder);
        MigrateDashboardResources(builder);
        MigrateSettingsResources(builder);
        MigrateCatalogResources(builder);
        MigrateCheckoutResources(builder);
        MigrateCommonResources(builder);
    }

    private static void MigrateDashboardResources(LocaleResourcesBuilder builder)
    {
        builder.AddOrUpdate("Admin.Dashboard.Editor.Dashboard.Global")
            .Value("Dashboard for everyone")
            .Value("fa", "داشبورد مشترک همه کاربران");
        builder.AddOrUpdate("Admin.Dashboard.Editor.Dashboard.User")
            .Value("My dashboard")
            .Value("fa", "داشبورد من");
        builder.AddOrUpdate("Admin.Dashboard.Editor.Customize")
            .Value("Customize dashboard")
            .Value("fa", "شخصی‌سازی داشبورد");
        builder.AddOrUpdate("Admin.Dashboard.Editor.View")
            .Value("Dashboard view")
            .Value("fa", "نمای داشبورد");
        builder.AddOrUpdate("Admin.Dashboard.Editor.RemoveWidgetConfirm")
            .Value("Really remove this widget?")
            .Value("fa", "آیا از حذف این ابزارک مطمئن هستید؟");
        builder.AddOrUpdate("Admin.Dashboard.Editor.ResetConfirm")
            .Value("Remove the customization immediately and return to the default dashboard? Unsaved changes will be discarded.")
            .Value("fa", "شخصی‌سازی حذف شود و داشبورد به حالت پیش‌فرض برگردد؟ تغییرات ذخیره‌نشده از بین می‌روند.");
        builder.AddOrUpdate("Admin.Dashboard.Editor.Widgets")
            .Value("Add widget")
            .Value("fa", "افزودن ابزارک");
        builder.AddOrUpdate("Admin.Dashboard.Editor.Search")
            .Value("Search widgets")
            .Value("fa", "جستجوی ابزارک‌ها");
        builder.AddOrUpdate("Admin.Dashboard.Editor.ResetPersonal")
            .Value("Reset to the shared dashboard")
            .Value("fa", "بازنشانی به داشبورد مشترک");
        builder.AddOrUpdate("Admin.Dashboard.Editor.ResetGlobal")
            .Value("Reset to the default dashboard")
            .Value("fa", "بازنشانی به داشبورد پیش‌فرض");
        builder.AddOrUpdate("Admin.Dashboard.Editor.SaveGlobal")
            .Value("Save for everyone")
            .Value("fa", "ذخیره برای همه کاربران");
        builder.AddOrUpdate("Admin.Dashboard.Editor.SaveGlobalConfirm")
            .Value("This dashboard will be saved as the shared default for all users. Personal dashboards will be retained. Do you want to continue?")
            .Value("fa", "این داشبورد به‌عنوان پیش‌فرض مشترک همه کاربران ذخیره می‌شود. داشبوردهای شخصی حفظ خواهند شد. آیا ادامه می‌دهید؟");
        builder.AddOrUpdate("Admin.Dashboard.Editor.ResetFailed")
            .Value("The dashboard could not be reset. Please try again.")
            .Value("fa", "داشبورد بازنشانی نشد. دوباره تلاش کنید.");
        builder.AddOrUpdate("Admin.Dashboard.Editor.Saved")
            .Value("Dashboard saved.")
            .Value("fa", "داشبورد ذخیره شد.");
        builder.AddOrUpdate("Admin.Dashboard.Editor.SelectionFailed")
            .Value("The dashboard was saved, but the view selection could not be saved.")
            .Value("fa", "داشبورد ذخیره شد، اما نمای انتخاب‌شده ذخیره نشد.");
        builder.AddOrUpdate("Admin.Dashboard.Editor.SaveFailed")
            .Value("Could not save the dashboard. Your draft is still available.")
            .Value("fa", "ذخیره داشبورد ناموفق بود. پیش‌نویس شما همچنان موجود است.");
        builder.AddOrUpdate("Admin.Dashboard.Editor.Invalid")
            .Value("The dashboard changes are invalid or no longer permitted.")
            .Value("fa", "تغییرات داشبورد نامعتبر است یا دیگر مجاز نیست.");
        builder.AddOrUpdate("Admin.Dashboard.Editor.DiscardConfirm")
            .Value("Discard your unsaved changes?")
            .Value("fa", "آیا تغییرات ذخیره‌نشده را کنار می‌گذارید؟");
        builder.AddOrUpdate("Admin.Dashboard.Editor.Move")
            .Value("Move widget")
            .Value("fa", "جابجایی ابزارک");
        builder.AddOrUpdate("Admin.Dashboard.Editor.Undo")
            .Value("Undo last change")
            .Value("fa", "واگرد آخرین تغییر");
        builder.AddOrUpdate("Admin.Dashboard.Editor.Redo")
            .Value("Redo last change")
            .Value("fa", "انجام دوباره آخرین تغییر");
        builder.AddOrUpdate("Admin.Dashboard.Editor.Configure")
            .Value("Configure widget")
            .Value("fa", "تنظیم ابزارک");
        builder.AddOrUpdate("Admin.Dashboard.Widget.Count")
            .Value("Number of displayed items")
            .Value("fa", "تعداد موارد نمایشی")
            .Hint("Show between 1 and 50 items.")
            .Hint("fa", "بین ۱ تا ۵۰ مورد نمایش داده شود.");
        builder.AddOrUpdate("Admin.Dashboard.Editor.Width")
            .Value("Change widget width")
            .Value("fa", "تغییر عرض ابزارک");
        builder.AddOrUpdate("Admin.Dashboard.Editor.Height")
            .Value("Change widget row span")
            .Value("fa", "تغییر تعداد ردیف‌های ابزارک");
        builder.AddOrUpdate("Permissions.DisplayName.Personalize")
            .Value("Customize own dashboard")
            .Value("fa", "شخصی‌سازی داشبورد خود");
        builder.AddOrUpdate("Permissions.DisplayName.ManageGlobal")
            .Value("Manage shared dashboard")
            .Value("fa", "مدیریت داشبورد مشترک");

        builder.AddOrUpdate("Permissions.DisplayName.CookieConsents")
            .Value("Cookie consent")
            .Value("fa", "رضایت کوکی‌ها");
        builder.AddOrUpdate("Admin.Dashboard.RefreshFailed")
            .Value("The widget could not be updated. Please try again.")
            .Value("fa", "به‌روزرسانی ابزارک ناموفق بود. دوباره تلاش کنید.");
        builder.AddOrUpdate("Admin.Dashboard.CookieConsents")
            .Value("Cookie consent")
            .Value("fa", "رضایت کوکی‌ها");

        string prefix = "Admin.Dashboard.CookieConsents.";

        builder.AddOrUpdate(prefix + "Description")
            .Value("Saved consent status by cookie category.")
            .Value("fa", "وضعیت رضایت ذخیره‌شده بر اساس دسته کوکی.");
        builder.AddOrUpdate(prefix + "Skipped")
            .Value("{0} unreadable or incomplete records were excluded.")
            .Value("fa", "{0} رکورد ناخوانا یا ناقص از محاسبه کنار گذاشته شد.");
        builder.AddOrUpdate(prefix + "Category")
            .Value("Category")
            .Value("fa", "دسته");
        builder.AddOrUpdate(prefix + "Accepted")
            .Value("Accepted")
            .Value("fa", "پذیرفته‌شده");
        builder.AddOrUpdate(prefix + "Declined")
            .Value("Not consented")
            .Value("fa", "پذیرفته‌نشده");

        builder.AddOrUpdate("Permissions.DisplayName.ContactRequests")
            .Value("Contact requests")
            .Value("fa", "درخواست‌های تماس");
        builder.AddOrUpdate("Admin.Dashboard.ContactRequests")
            .Value("Contact enquiries")
            .Value("fa", "درخواست‌های تماس");
        builder.AddOrUpdate("Admin.Dashboard.ContactRequests.Description")
            .Value("The latest newly recorded contact enquiries with links to their messages.")
            .Value("fa", "آخرین درخواست‌های تماس ثبت‌شده همراه با پیوند پیام‌های آن‌ها.");
        builder.AddOrUpdate("Admin.Dashboard.ContactRequests.Empty")
            .Value("Future contact enquiries will appear here. Existing enquiries are not added retroactively.")
            .Value("fa", "درخواست‌های تماس آینده در این بخش نمایش داده می‌شوند. درخواست‌های قبلی به‌صورت خودکار اضافه نمی‌شوند.");

        builder.AddOrUpdate("Admin.Dashboard.Labels.ByQuantity")
            .Value("By quantity")
            .Value("fa", "بر اساس تعداد");
        builder.AddOrUpdate("Admin.Dashboard.Labels.ByAmount")
            .Value("By amount")
            .Value("fa", "بر اساس مبلغ");
        builder.AddOrUpdate("Admin.Dashboard.Labels.OrderCount")
            .Value("Orders")
            .Value("fa", "تعداد سفارش‌ها");
        builder.AddOrUpdate("Admin.Dashboard.Labels.Customer")
            .Value("Customer")
            .Value("fa", "مشتری");
        builder.Delete(
            "Admin.SalesReport.ByQuantity",
            "Admin.SalesReport.ByAmount",
            "Admin.Customers.Reports.BestBy.Fields.Customer");

        builder.AddOrUpdate("Permissions.DisplayName.PaymentMethods")
            .Value("Payment methods")
            .Value("fa", "روش‌های پرداخت");
        builder.AddOrUpdate("Admin.Dashboard.PaymentMethods")
            .Value("Payment methods")
            .Value("fa", "روش‌های پرداخت");
        builder.AddOrUpdate("Admin.Dashboard.PaymentMethods.Description")
            .Value("Active payment methods ranked by order count or order total, including tax and shipping, across all order dates and statuses.")
            .Value("fa", "روش‌های پرداخت فعال، رتبه‌بندی‌شده بر اساس تعداد یا مبلغ کل سفارش‌ها شامل مالیات و ارسال، در همه تاریخ‌ها و وضعیت‌های سفارش.");
        builder.AddOrUpdate("Admin.Dashboard.PaymentMethods.Name")
            .Value("Payment method")
            .Value("fa", "روش پرداخت");
        builder.AddOrUpdate("Admin.Dashboard.PaymentMethods.OrderCount")
            .Value("Orders")
            .Value("fa", "تعداد سفارش‌ها");
        builder.AddOrUpdate("Admin.Dashboard.PaymentMethods.DisplaySettings")
            .Value("Display")
            .Value("fa", "نمایش");
        builder.AddOrUpdate("Admin.Dashboard.PaymentMethods.FeeSettings")
            .Value("Payment fees")
            .Value("fa", "کارمزد پرداخت");

        builder.AddOrUpdate("Admin.Dashboard.PaymentMethods.EstimatedFees")
            .Value("Estimated fees")
            .Value("fa", "کارمزد برآوردی");
        builder.AddOrUpdate("Admin.Dashboard.PaymentMethods.FeeNotConfigured")
            .Value("No fee configured.")
            .Value("fa", "هیچ کارمزدی تنظیم نشده است.");
        builder.AddOrUpdate("Admin.Dashboard.PaymentMethods.FeeNotice")
            .Value("The widget uses these settings to estimate payment fees for all paid orders. Changes also apply to past orders. The calculation includes tax and shipping but does not account for refunds.")
            .Value("fa", "ابزارک با استفاده از این تنظیمات، کارمزد پرداخت تمام سفارش‌های پرداخت‌شده را برآورد می‌کند. تغییرات برای سفارش‌های گذشته نیز اعمال می‌شوند. محاسبه شامل مالیات و ارسال است، اما بازپرداخت‌ها را در نظر نمی‌گیرد.");

        builder.AddOrUpdate("Permissions.DisplayName.Dashboard")
            .Value("Dashboard")
            .Value("fa", "داشبورد");
        builder.AddOrUpdate("Permissions.DisplayName.Widgets")
            .Value("Widgets")
            .Value("fa", "ابزارک‌ها");
        builder.AddOrUpdate("Permissions.DisplayName.Sales")
            .Value("Sales")
            .Value("fa", "فروش");
        builder.AddOrUpdate("Permissions.DisplayName.Customers")
            .Value("Customers")
            .Value("fa", "مشتریان");
        builder.AddOrUpdate("Permissions.DisplayName.IncompleteOrders")
            .Value("Incomplete orders")
            .Value("fa", "سفارش‌های ناقص");
        builder.AddOrUpdate("Permissions.DisplayName.Orders")
            .Value("Order statistics")
            .Value("fa", "آمار سفارش‌ها");
        builder.AddOrUpdate("Permissions.DisplayName.Bestsellers")
            .Value("Bestsellers")
            .Value("fa", "پرفروش‌ترین محصولات");
        builder.AddOrUpdate("Permissions.DisplayName.LatestOrders")
            .Value("Latest orders")
            .Value("fa", "آخرین سفارش‌ها");
        builder.AddOrUpdate("Permissions.DisplayName.RegisteredCustomers")
            .Value("Customer registrations")
            .Value("fa", "ثبت‌نام مشتریان");
        builder.AddOrUpdate("Permissions.DisplayName.TopCustomers")
            .Value("Top customers")
            .Value("fa", "مشتریان برتر");
        builder.AddOrUpdate("Permissions.DisplayName.StoreReport")
            .Value("Store statistics")
            .Value("fa", "آمار فروشگاه");
        builder.AddOrUpdate("Permissions.DisplayName.NewsFeed")
            .Value("News")
            .Value("fa", "اخبار");

        builder.AddOrUpdate("Admin.Dashboard")
            .Value("Dashboard")
            .Value("fa", "داشبورد");
        builder.AddOrUpdate("Admin.Dashboard.Customize")
            .Value("Customize dashboard")
            .Value("fa", "شخصی‌سازی داشبورد");
    }

    private static void MigrateSettingsResources(LocaleResourcesBuilder builder)
    {
        builder.AddOrUpdate("Admin.Configuration.Settings.StoreScope.OwnValues")
            .Value("Break inheritance")
            .Value("fa", "لغو ارث‌بری تنظیمات")
            .Hint("Use separate values for all settings on this page in this store.")
            .Hint("fa", "برای تمام تنظیمات این صفحه در این فروشگاه از مقادیر مستقل استفاده کنید.");

        string prefix = "Admin.Configuration.Settings.Catalog.";

        builder.AddOrUpdate(prefix + "ShowManufacturersOnHomepage")
            .Value("Show manufacturers on the homepage")
            .Value("fa", "نمایش برندها در صفحه اصلی");
        builder.AddOrUpdate(prefix + "ManufacturerItemsToDisplayOnHomepage")
            .Value("Maximum number of manufacturers on the homepage")
            .Value("fa", "حداکثر تعداد برندها در صفحه اصلی")
            .Hint("Specifies the maximum number of manufacturers displayed on the homepage.")
            .Hint("fa", "حداکثر تعداد برندهای نمایش‌داده‌شده در صفحه اصلی را مشخص می‌کند.");
        builder.AddOrUpdate(prefix + "ShowManufacturersInOffCanvas")
            .Value("Show manufacturers in the OffCanvas menu")
            .Value("fa", "نمایش برندها در منوی کشویی کناری")
            .Hint("Specifies whether manufacturers are displayed in the OffCanvas menu. This is the navigation menu that slides in from the side and that customers open using the menu button on mobile devices.")
            .Hint("fa", "مشخص می‌کند برندها در منوی کشویی کناری نمایش داده شوند یا خیر. این منوی ناوبری از کنار باز می‌شود و مشتریان در موبایل آن را با دکمه منو باز می‌کنند.");
        builder.AddOrUpdate(prefix + "ManufacturerItemsToDisplayInOffcanvasMenu")
            .Value("Maximum number of manufacturers in the OffCanvas menu")
            .Value("fa", "حداکثر تعداد برندها در منوی کشویی کناری")
            .Hint("Specifies the maximum number of manufacturers displayed in the OffCanvas menu.")
            .Hint("fa", "حداکثر تعداد برندهای نمایش‌داده‌شده در منوی کشویی کناری را مشخص می‌کند.");
        builder.AddOrUpdate(prefix + "ShowManufacturerPictures.Hint")
            .Value("Specifies whether manufacturer images are displayed in manufacturer lists on the homepage and in the OffCanvas menu.")
            .Value("fa", "مشخص می‌کند تصاویر برندها در فهرست برندهای صفحه اصلی و منوی کشویی کناری نمایش داده شوند یا خیر.");
        builder.AddOrUpdate(prefix + "HideManufacturerDefaultPictures")
            .Value("Hide manufacturer placeholder images")
            .Value("fa", "پنهان کردن تصاویر جایگزین برندها");
        builder.AddOrUpdate(prefix + "SortManufacturersAlphabetically")
            .Value("Sort manufacturer overview alphabetically")
            .Value("fa", "مرتب‌سازی الفبایی فهرست برندها");

        builder.AddOrUpdate(prefix + "AllowDifferingEmailAddressForEmailAFriend")
            .Value("Allow a different email address")
            .Value("fa", "اجازه استفاده از نشانی ایمیل متفاوت")
            .Hint("Specifies whether customers can change their own email address in the product recommendation form. Otherwise, the address from their customer account is used and cannot be edited. Enable this option also if guests are allowed to recommend products by email.")
            .Hint("fa", "مشخص می‌کند مشتریان بتوانند نشانی ایمیل خود را در فرم معرفی محصول تغییر دهند یا خیر. در غیر این صورت نشانی حساب مشتری استفاده می‌شود و قابل ویرایش نیست. اگر مهمانان مجاز به معرفی محصول با ایمیل هستند، این گزینه را نیز فعال کنید.");

        builder.AddOrUpdate(prefix + "NotifyStoreOwnerAboutNewProductReviews")
            .Value("Notify about new reviews by email")
            .Value("fa", "اطلاع‌رسانی نظرات جدید با ایمیل")
            .Hint("Specifies whether the store owner is notified by email when a new product review is submitted.")
            .Hint("fa", "مشخص می‌کند هنگام ثبت نظر جدید محصول، با ایمیل به مالک فروشگاه اطلاع داده شود یا خیر.");

        builder.AddOrUpdate(prefix + "ReviewsDisplay")
            .Value("Show reviews…")
            .Value("fa", "نمایش نظرات…");
        builder.AddOrUpdate(prefix + "ShowProductReviewsInProductLists")
            .Value("In product lists")
            .Value("fa", "در فهرست محصولات");
        builder.AddOrUpdate(prefix + "ShowProductReviewsInProductDetail")
            .Value("On the product detail page")
            .Value("fa", "در صفحه جزئیات محصول");

        builder.AddOrUpdate(prefix + "ProductReviewsGroup")
            .Value("Product reviews")
            .Value("fa", "نظرات محصولات");
        builder.AddOrUpdate(prefix + "ProductContactGroup")
            .Value("Product inquiries & recommendations")
            .Value("fa", "پرسش‌ها و معرفی محصولات");
        builder.AddOrUpdate(prefix + "EmailAFriendEnabled")
            .Value("Enable product recommendations by email")
            .Value("fa", "فعال‌سازی معرفی محصول با ایمیل")
            .Hint("Specifies whether customers can recommend a product by email.")
            .Hint("fa", "مشخص می‌کند مشتریان بتوانند محصول را با ایمیل معرفی کنند یا خیر.");

        prefix = "Admin.Configuration.Settings.Price.";

        builder.AddOrUpdate(prefix + "ShowOfferCountdownRemainingHours")
            .Value("Show countdown before offer ends")
            .Value("fa", "نمایش شمارش معکوس پیش از پایان پیشنهاد")
            .Hint("Specifies how many hours before an offer ends a countdown is displayed on the product detail page and in the shopping cart. A value of 72 hours displays it during the last three days. Only applies to offers with an end date. Leave the field empty to disable the countdown. A setting on the discount takes precedence.")
            .Hint("fa", "مشخص می‌کند چند ساعت پیش از پایان پیشنهاد، شمارش معکوس در صفحه جزئیات محصول و سبد خرید نمایش داده شود. مقدار ۷۲ ساعت آن را در سه روز پایانی نمایش می‌دهد. فقط برای پیشنهادهای دارای تاریخ پایان کاربرد دارد. برای غیرفعال کردن شمارش معکوس فیلد را خالی بگذارید. تنظیم مربوط به تخفیف اولویت دارد.");

        builder.AddOrUpdate(prefix + "ApplyTierPricePercentageToAttributePriceAdjustments")
            .Value("Apply tier discount to variant surcharges and reductions")
            .Value("fa", "اعمال تخفیف پلکانی بر افزایش و کاهش قیمت گونه‌ها")
            .Hint("Specifies whether percentage tier discounts also apply to price surcharges and reductions for variant options. For example, a 10% tier discount reduces a variant surcharge from €5.00 to €4.50. Applies to order quantities greater than 1 and not to variant options linked to products.")
            .Hint("fa", "مشخص می‌کند تخفیف پلکانی درصدی بر افزایش و کاهش قیمت گزینه‌های گونه نیز اعمال شود یا خیر. برای مثال، تخفیف پلکانی ۱۰٪ افزایش قیمت گونه را از €5.00 به €4.50 کاهش می‌دهد. برای تعداد سفارش بیشتر از ۱ اعمال می‌شود و شامل گزینه‌های گونه مرتبط با محصول نیست.");

        builder.AddOrUpdate(prefix + "CheckListPrices")
            .Value("Check when displaying list prices…")
            .Value("fa", "بررسی هنگام نمایش قیمت‌های فهرست…");
        builder.AddOrUpdate(prefix + "ValidateDiscountLimitationsInLists")
            .Value("Discount usage limits")
            .Value("fa", "محدودیت‌های استفاده از تخفیف");
        builder.AddOrUpdate(prefix + "ValidateDiscountRulesInLists")
            .Value("Cart rules for discounts")
            .Value("fa", "قواعد سبد خرید برای تخفیف");
        builder.AddOrUpdate(prefix + "ValidateDiscountGiftCardsInLists")
            .Value("Gift cards in the cart")
            .Value("fa", "کارت‌های هدیه در سبد خرید")
            .Hint("Checks for gift card products in the cart. The current implementation only rejects discounts on the order total or subtotal when gift cards are present. Regular product list price calculation processes product, category and manufacturer discounts, so this check currently has no effect there. This does not refer to redeemed coupon codes.")
            .Hint("fa", "وجود محصولات کارت هدیه در سبد خرید را بررسی می‌کند. پیاده‌سازی فعلی فقط در صورت وجود کارت هدیه، تخفیف مبلغ کل یا جمع جزء سفارش را رد می‌کند. محاسبه عادی قیمت فهرست محصولات، تخفیف محصول، دسته‌بندی و برند را پردازش می‌کند؛ بنابراین این بررسی فعلاً در آن اثری ندارد. منظور کدهای کوپن مصرف‌شده نیست.");

        builder.AddOrUpdate(prefix + "IgnoreDiscounts")
            .Value("Disable discounts")
            .Value("fa", "غیرفعال کردن تخفیف‌ها")
            .Hint("Specifies whether configured discounts are disregarded during price calculation. Special prices, tier prices and discounts on bundle items are not affected.")
            .Hint("fa", "مشخص می‌کند تخفیف‌های تنظیم‌شده هنگام محاسبه قیمت نادیده گرفته شوند یا خیر. قیمت‌های ویژه، قیمت‌های پلکانی و تخفیف اقلام بسته ترکیبی تحت تأثیر قرار نمی‌گیرند.");

        builder.AddOrUpdate(prefix + "ShowLoginForPriceNote.Hint")
            .Value("Specifies whether the product detail page displays the message 'Prices are displayed after login.' when the visitor is not allowed to see prices. To display prices only to logged-in customers, revoke the price display permission for the 'Guests' customer group under 'Access control' and grant it to registered customers.")
            .Value("fa", "مشخص می‌کند اگر بازدیدکننده مجاز به مشاهده قیمت نباشد، پیام «قیمت‌ها پس از ورود نمایش داده می‌شوند» در صفحه جزئیات محصول نمایش داده شود یا خیر. برای نمایش قیمت فقط به مشتریان واردشده، مجوز نمایش قیمت گروه «مهمانان» را در بخش «کنترل دسترسی» لغو و به مشتریان ثبت‌نام‌شده اعطا کنید.");

        builder.AddOrUpdate(prefix + "ShowVariantCombinationPriceAdjustment")
            .Value("Show surcharges and reductions for variants")
            .Value("fa", "نمایش افزایش و کاهش قیمت گونه‌ها")
            .Hint("Specifies whether price surcharges and reductions are displayed for variant options, for example 'Extra large (+ €5.00)'. This setting only affects the display; surcharges and reductions are still included in the product price.")
            .Hint("fa", "مشخص می‌کند افزایش و کاهش قیمت گزینه‌های گونه، مانند «خیلی بزرگ (+ €5.00)» نمایش داده شود یا خیر. این تنظیم فقط بر نمایش اثر دارد؛ افزایش و کاهش قیمت همچنان در قیمت محصول لحاظ می‌شود.");

        prefix = "Admin.Configuration.Settings.Catalog.";

        builder.AddOrUpdate(prefix + "ProductsAlsoPurchasedEnabled")
            .Value("Enable 'Also purchased'")
            .Value("fa", "فعال‌سازی «خریدهای همراه»")
            .Hint("Specifies whether products ordered together with this product are displayed on the product detail page.")
            .Hint("fa", "مشخص می‌کند محصولات سفارش‌داده‌شده همراه این محصول در صفحه جزئیات محصول نمایش داده شوند یا خیر.");
        builder.AddOrUpdate(prefix + "ProductsAlsoPurchasedNumber")
            .Value("Maximum number of products")
            .Value("fa", "حداکثر تعداد محصولات")
            .Hint("Specifies the maximum number of products displayed in the 'Also purchased' section.")
            .Hint("fa", "حداکثر تعداد محصولات نمایش‌داده‌شده در بخش «خریدهای همراه» را مشخص می‌کند.");
        builder.AddOrUpdate(prefix + "RecentlyViewedProductsEnabled")
            .Value("Enable 'Recently viewed'")
            .Value("fa", "فعال‌سازی «آخرین بازدیدها»")
            .Hint("Specifies whether customers can see their recently viewed products on a dedicated overview page and in additional product overviews throughout the store.")
            .Hint("fa", "مشخص می‌کند مشتریان بتوانند محصولات اخیراً مشاهده‌شده را در صفحه اختصاصی و فهرست‌های اضافی محصولات در سراسر فروشگاه ببینند یا خیر.");
        builder.AddOrUpdate(prefix + "RecentlyViewedProductsNumber")
            .Value("Maximum number of products")
            .Value("fa", "حداکثر تعداد محصولات")
            .Hint("Specifies the maximum number of products displayed in the 'Recently viewed' section.")
            .Hint("fa", "حداکثر تعداد محصولات نمایش‌داده‌شده در بخش «آخرین بازدیدها» را مشخص می‌کند.");
        builder.AddOrUpdate(prefix + "RecentlyAddedProductsEnabled")
            .Value("Enable 'New arrivals'")
            .Value("fa", "فعال‌سازی «محصولات جدید»")
            .Hint("Specifies whether customers can view the most recently added products on the 'New arrivals' page.")
            .Hint("fa", "مشخص می‌کند مشتریان بتوانند آخرین محصولات اضافه‌شده را در صفحه «محصولات جدید» ببینند یا خیر.");
        builder.AddOrUpdate(prefix + "RecentlyAddedProductsNumber")
            .Value("Maximum number of products")
            .Value("fa", "حداکثر تعداد محصولات")
            .Hint("Specifies the maximum number of products displayed in the 'New arrivals' section.")
            .Hint("fa", "حداکثر تعداد محصولات نمایش‌داده‌شده در بخش «محصولات جدید» را مشخص می‌کند.");

        builder.AddOrUpdate(prefix + "ShowLinkedAttributeValueQuantity")
            .Value("Show product quantity in variant selection")
            .Value("fa", "نمایش تعداد محصول در انتخاب گونه")
            .Hint("Specifies whether variant options linked to a product display the configured quantity before the name, for example '2 x spare battery'. The quantity is only displayed when it is greater than 1 and the customer is allowed to see prices.")
            .Hint("fa", "مشخص می‌کند گزینه‌های گونه مرتبط با یک محصول، تعداد تنظیم‌شده را قبل از نام نمایش دهند یا خیر؛ مانند «۲ × باتری یدکی». تعداد فقط زمانی نمایش داده می‌شود که بیشتر از ۱ باشد و مشتری مجاز به دیدن قیمت‌ها باشد.");
        builder.AddOrUpdate(prefix + "ShowLinkedAttributeValueImage")
            .Value("Show product image in variant selection")
            .Value("fa", "نمایش تصویر محصول در انتخاب گونه")
            .Hint("Specifies whether variant options linked to a product use the linked product's first image as a thumbnail. The display depends on the variant attribute's control type.")
            .Hint("fa", "مشخص می‌کند گزینه‌های گونه مرتبط با یک محصول از اولین تصویر محصول مرتبط به‌عنوان تصویر بندانگشتی استفاده کنند یا خیر. نمایش به نوع کنترل ویژگی گونه بستگی دارد.");

        builder.AddOrUpdate(prefix + "AdditionalProductOverviews")
            .Value("Additional product overviews")
            .Value("fa", "فهرست‌های اضافی محصولات");
        builder.AddOrUpdate(prefix + "ShowProductCondition")
            .Value("Item condition")
            .Value("fa", "وضعیت کالا");
        builder.AddOrUpdate(prefix + "ShowProductTags")
            .Value("Tags")
            .Value("fa", "برچسب‌ها");
        builder.AddOrUpdate(prefix + "ShowManufacturerInProductDetail")
            .Value("Manufacturer/brand")
            .Value("fa", "برند");
        builder.AddOrUpdate(prefix + "ShowManufacturerPicturesInProductDetail")
            .Value("Brand logo")
            .Value("fa", "نشان برند");

        builder.AddOrUpdate(prefix + "ShowShortDescriptionInGridStyleLists")
            .Value("Short description")
            .Value("fa", "توضیح کوتاه");
        builder.AddOrUpdate(prefix + "ShowManufacturerInGridStyleLists")
            .Value("Manufacturer/brand")
            .Value("fa", "برند");
        builder.AddOrUpdate(prefix + "ShowProductOptionsInLists")
            .Value("Variant names")
            .Value("fa", "نام گونه‌ها");
        builder.AddOrUpdate(prefix + "ShowColorSquaresInLists")
            .Value("Color variants")
            .Value("fa", "گونه‌های رنگی");
        builder.AddOrUpdate(prefix + "ShowManufacturerLogoInLists")
            .Value("Brand logo instead of brand name")
            .Value("fa", "نشان برند به‌جای نام برند");
        builder.AddOrUpdate(prefix + "LinkManufacturerLogoInLists")
            .Value("Link brand logo")
            .Value("fa", "پیونددار کردن نشان برند");

        builder.AddOrUpdate(prefix + "IgnoreFeaturedProducts")
            .Value("Hide featured products block")
            .Value("fa", "پنهان کردن بخش محصولات ویژه")
            .Hint("Disables the separate featured products block on category and manufacturer pages. Whether featured products appear in the regular product list is controlled by 'Show featured products in lists'.")
            .Hint("fa", "بخش مستقل محصولات ویژه را در صفحات دسته‌بندی و برند غیرفعال می‌کند. نمایش محصولات ویژه در فهرست عادی محصولات با گزینه «نمایش محصولات ویژه در فهرست‌ها» کنترل می‌شود.");

        builder.AddOrUpdate(prefix + "IncludeInCompareProducts")
            .Value("Include in product comparisons…")
            .Value("fa", "موارد قابل نمایش در مقایسه محصولات…");
        builder.AddOrUpdate(prefix + "IncludeShortDescriptionInCompareProducts")
            .Value("Short description")
            .Value("fa", "توضیح کوتاه");
        builder.AddOrUpdate(prefix + "IncludeFullDescriptionInCompareProducts")
            .Value("Full description")
            .Value("fa", "توضیح کامل");

        builder.AddOrUpdate(prefix + "ShowProductInformation")
            .Value("Show product information…")
            .Value("fa", "نمایش اطلاعات محصول…");
        builder.AddOrUpdate(prefix + "ShowProductSku")
            .Value("SKU")
            .Value("fa", "شناسه کالا (SKU)")
            .Hint("Specifies whether SKUs are displayed on product detail pages, in the list view of product lists, in product comparisons, in the shopping cart, on the wishlist and during checkout. Also applies to order and shipment details and printed orders and packing slips.")
            .Hint("fa", "مشخص می‌کند شناسه کالا در صفحات جزئیات محصول، نمای فهرستی محصولات، مقایسه محصولات، سبد خرید، علاقه‌مندی‌ها و نهایی‌سازی سفارش نمایش داده شود یا خیر. این تنظیم شامل جزئیات سفارش و محموله و چاپ سفارش و برگه بسته‌بندی نیز می‌شود.");
        builder.AddOrUpdate(prefix + "ShowManufacturerPartNumber")
            .Value("Manufacturer part number")
            .Value("fa", "شماره قطعه سازنده")
            .Hint("Check the box to show manufacturer part numbers in public store.")
            .Hint("fa", "برای نمایش شماره قطعه سازنده در فروشگاه عمومی این گزینه را فعال کنید.");
        builder.AddOrUpdate(prefix + "ShowGtin")
            .Value("GTIN")
            .Value("fa", "GTIN")
            .Hint("Check the box to show GTIN in public store.")
            .Hint("fa", "برای نمایش GTIN در فروشگاه عمومی این گزینه را فعال کنید.");
        builder.AddOrUpdate(prefix + "ShowWeight")
            .Value("Weight")
            .Value("fa", "وزن")
            .Hint("Specifies whether the product weight is displayed on the product detail page, in the list view of product lists and in product comparisons. Weight display in the shopping cart is configured separately in the shopping cart settings.")
            .Hint("fa", "مشخص می‌کند وزن محصول در صفحه جزئیات محصول، نمای فهرستی محصولات و مقایسه محصولات نمایش داده شود یا خیر. نمایش وزن در سبد خرید جداگانه در تنظیمات سبد خرید تعیین می‌شود.");
        builder.AddOrUpdate(prefix + "ShowDimensions")
            .Value("Dimensions")
            .Value("fa", "ابعاد")
            .Hint("Specifies whether width, height and length are displayed on the product detail page, in the list view of product lists and in product comparisons.")
            .Hint("fa", "مشخص می‌کند عرض، ارتفاع و طول در صفحه جزئیات محصول، نمای فهرستی محصولات و مقایسه محصولات نمایش داده شوند یا خیر.");
        builder.AddOrUpdate(prefix + "ShowDefaultQuantityUnit")
            .Value("Use default quantity unit")
            .Value("fa", "استفاده از واحد فروش پیش‌فرض")
            .Hint("Specifies whether the default quantity unit is used when no quantity unit is assigned to the product.")
            .Hint("fa", "مشخص می‌کند اگر واحد فروشی به محصول اختصاص نیافته باشد، از واحد فروش پیش‌فرض استفاده شود یا خیر.");
        builder.AddOrUpdate(prefix + "ShowDefaultDeliveryTime")
            .Value("Use default delivery time")
            .Value("fa", "استفاده از زمان تحویل پیش‌فرض")
            .Hint("Specifies whether the default delivery time is used when no delivery time is assigned to the product.")
            .Hint("fa", "مشخص می‌کند اگر زمان تحویلی به محصول اختصاص نیافته باشد، از زمان تحویل پیش‌فرض استفاده شود یا خیر.");

        builder.AddOrUpdate("Admin.CatalogSettings.ProductDisplay")
            .Value("Shared product settings")
            .Value("fa", "تنظیمات مشترک محصولات");
        builder.AddOrUpdate("Admin.CatalogSettings.ProductDisplay.Info")
            .Value("These settings are used in multiple places in the store. For example, the SKU display setting also controls its display on orders; the placeholder image setting applies to products and the shopping cart, among other places.")
            .Value("fa", "این تنظیمات در چند بخش فروشگاه استفاده می‌شوند. برای مثال، تنظیم نمایش SKU نمایش آن در سفارش‌ها را نیز کنترل می‌کند؛ تنظیم تصویر جایگزین نیز در محصول، سبد خرید و بخش‌های دیگر اعمال می‌شود.");

        builder.AddOrUpdate(prefix + "DefaultProductListPageSize")
            .Value("Products per page")
            .Value("fa", "تعداد محصولات در هر صفحه")
            .Hint("Specifies how many products are displayed on a product list page.")
            .Hint("fa", "مشخص می‌کند چند محصول در هر صفحه فهرست محصولات نمایش داده شود.");

        builder.AddOrUpdate(prefix + "ProductTileContent")
            .Value("Product tile content")
            .Value("fa", "محتوای کارت محصول");

        builder.AddOrUpdate(prefix + "AllowProductViewModeChanging.Hint")
            .Value("Displays a switch between grid and list views in product lists for customers. The initial view is set with 'Default view mode'.")
            .Value("fa", "امکان تغییر بین نمای شبکه‌ای و فهرستی را برای مشتریان در فهرست محصولات فراهم می‌کند. نمای اولیه با «حالت نمایش پیش‌فرض» تعیین می‌شود.");

        builder.AddOrUpdate(prefix + "KeepOnSubPages")
            .Value("Keep when paging and filtering…")
            .Value("fa", "حفظ محتوا هنگام صفحه‌بندی و فیلتر…")
            .Hint("Specifies which content remains visible from page 2 of the product list onwards and when filters are active.")
            .Hint("fa", "مشخص می‌کند از صفحه دوم فهرست محصولات به بعد و هنگام فعال بودن فیلترها کدام محتوا قابل مشاهده باقی بماند.");
        builder.AddOrUpdate(prefix + "IncludeFeaturedProductsInSubPages")
            .Value("Featured products")
            .Value("fa", "محصولات ویژه");
        builder.AddOrUpdate(prefix + "ShowSubCategoriesInSubPages")
            .Value("Subcategories")
            .Value("fa", "زیر‌دسته‌بندی‌ها")
            .Hint("Keeps subcategories visible from page 2 onwards and when filters are active. Only applies when subcategories are displayed above the product list.")
            .Hint("fa", "زیر‌دسته‌بندی‌ها را از صفحه دوم به بعد و هنگام فعال بودن فیلترها قابل مشاهده نگه می‌دارد. فقط زمانی اعمال می‌شود که زیر‌دسته‌بندی‌ها بالای فهرست محصولات نمایش داده شوند.");
        builder.AddOrUpdate(prefix + "ShowDescriptionInSubPages")
            .Value("Page descriptions")
            .Value("fa", "توضیحات صفحه")
            .Hint("Keeps category and manufacturer descriptions visible from page 2 onwards and when filters are active.")
            .Hint("fa", "توضیحات دسته‌بندی و برند را از صفحه دوم به بعد و هنگام فعال بودن فیلترها قابل مشاهده نگه می‌دارد.");

        builder.AddOrUpdate("Admin.Configuration.Settings.Order.ReturnRequestReasons")
            .Value("Available return reasons")
            .Value("fa", "دلایل قابل انتخاب مرجوعی")
            .Hint("Specify the reasons customers can select when submitting a return request. Add a separate entry for each reason.")
            .Hint("fa", "دلایلی را مشخص کنید که مشتریان هنگام ثبت درخواست مرجوعی می‌توانند انتخاب کنند. برای هر دلیل یک مورد جداگانه اضافه کنید.");

        builder.AddOrUpdate("Admin.Configuration.Settings.Order.ReturnRequestActions")
            .Value("Available return actions")
            .Value("fa", "اقدامات قابل انتخاب مرجوعی")
            .Hint("Specify the actions customers can select when submitting a return request. Add a separate entry for each action. These actions are not used for legal withdrawal.")
            .Hint("fa", "اقداماتی را مشخص کنید که مشتریان هنگام ثبت درخواست مرجوعی می‌توانند انتخاب کنند. برای هر اقدام یک مورد جداگانه اضافه کنید. این اقدامات برای انصراف قانونی از قرارداد استفاده نمی‌شوند.");

        builder.AddOrUpdate(prefix + "DefaultPageSizeOptions")
            .Value("Page size options")
            .Value("fa", "گزینه‌های اندازه صفحه")
            .Hint("Specify the page sizes customers can select in product lists.")
            .Hint("fa", "اندازه‌های صفحه قابل انتخاب برای مشتریان در فهرست محصولات را مشخص کنید.");

        builder.AddOrUpdate("Admin.Configuration.Settings.CustomerUser.Salutations")
            .Value("Salutations")
            .Value("fa", "عناوین خطاب")
            .Hint("Specify the entries available for salutation selection when entering an address.")
            .Hint("fa", "موارد قابل انتخاب برای عنوان خطاب هنگام ورود نشانی را مشخص کنید.");

        builder.AddOrUpdate("Admin.Configuration.Settings.CustomerUser.CustomerNameAllowedCharacters")
            .Value("Additional username characters")
            .Value("fa", "نویسه‌های اضافی نام کاربری")
            .Hint("When this field contains a value, usernames may contain the default characters a-z, A-Z, 0-9, space, -, ., _, @ and +, as well as the characters entered here."
            + " Leave empty to allow all characters.")
            .Hint("fa", "اگر این فیلد مقدار داشته باشد، نام کاربری می‌تواند علاوه بر نویسه‌های واردشده در اینجا، شامل نویسه‌های پیش‌فرض a-z، A-Z، 0-9، فاصله، -، .، _، @ و + باشد. برای مجاز بودن همه نویسه‌ها، فیلد را خالی بگذارید.");

        const string defaultCharsStr = "<code>a-z</code>, <code>A-Z</code>, <code>0-9</code>, <code>-</code>, <code>.</code>, <code>_</code>, <code>@</code>, <code>+</code>";
        const string additionalCharsStr = "<code id=\"username-additional-characters\"></code>";

        builder.AddOrUpdate("Admin.Configuration.Settings.CustomerUser.CustomerNameAllowedCharacters.AdminHint")
            .Value($"Allowed default characters: {defaultCharsStr}, including spaces. Additionally allowed: {additionalCharsStr}.")
            .Value("fa", $"نویسه‌های پیش‌فرض مجاز: {defaultCharsStr}، شامل فاصله. نویسه‌های اضافی مجاز: {additionalCharsStr}.");

        builder.AddOrUpdate("Admin.Configuration.Settings.CustomerUser.CustomerNameAllowedCharacters.AllCharactersHint")
            .Value("All characters are allowed.")
            .Value("fa", "همه نویسه‌ها مجاز هستند.");

        builder.AddOrUpdate("Common.Variants")
            .Value("Variants")
            .Value("fa", "گونه‌ها");

        builder.AddOrUpdate(prefix + "DisplayAllImagesNumber")
            .Value("Show all product images up to")
            .Value("fa", "نمایش تمام تصاویر محصول تا تعداد")
            .Hint("Specifies the total number of product images up to which all images are displayed. When there are more images, the gallery only shows images of the selected variant and images not assigned to any variant. The limit can be set individually for each product.")
            .Hint("fa", "حداکثر تعداد کل تصاویر محصول را که تا آن همه تصاویر نمایش داده می‌شوند مشخص می‌کند. اگر تعداد تصاویر بیشتر باشد، گالری فقط تصاویر گونه انتخاب‌شده و تصاویر فاقد گونه را نمایش می‌دهد. این محدودیت برای هر محصول قابل تنظیم است.");

        prefix = "Admin.Configuration.Settings.Price.";

        builder.AddOrUpdate(prefix + "RulesCalculateIncludingTax")
            .Value("Cart rules calculate amounts including tax")
            .Value("fa", "محاسبه مبالغ قواعد سبد خرید با مالیات")
            .Hint("Specifies whether shopping cart rules calculate amounts as inclusive of or exclusive of tax. If not specified (default), the tax settings for the respective shopping cart or customer apply.")
            .Hint("fa", "مشخص می‌کند قواعد سبد خرید مبالغ را با مالیات یا بدون مالیات محاسبه کنند. اگر تعیین نشود (پیش‌فرض)، تنظیمات مالیاتی سبد خرید یا مشتری مربوطه اعمال می‌شود.");

        builder.AddOrUpdate("Admin.Configuration.Settings.Performance.MaxVariantPriceCalculations")
            .Value("Maximum number of price calculations for color and image swatches")
            .Value("fa", "حداکثر تعداد محاسبات قیمت نمونه‌های رنگ و تصویر")
            .Hint("Maximum number of full price calculations for color and image swatches, provided that attribute combinations with fixed prices exist. If this limit is exceeded, the prices for swatches are hidden.")
            .Hint("fa", "حداکثر تعداد محاسبات کامل قیمت برای نمونه‌های رنگ و تصویر، به شرط وجود ترکیب ویژگی با قیمت ثابت. اگر از این حد عبور شود، قیمت نمونه‌ها پنهان خواهد شد.");

        builder.AddOrUpdate("Admin.Configuration.Settings.CustomerUser.CustomerFormFields.Description")
            .Value("Manage form fields that are displayed during registration. In order to ensure the address transfer from the registration form, it is necessary that the following fields are activated and filled in by the customer:<ul class=\"mb-0\"><li>First name</li><li>Last name</li><li>Email</li><li>and all fields that are selected as required in the tab <b>Addresses</b></li></ul>")
            .Value("fa", "فیلدهای فرم نمایش‌داده‌شده هنگام ثبت‌نام را مدیریت کنید. برای انتقال صحیح نشانی از فرم ثبت‌نام، لازم است فیلدهای زیر فعال باشند و مشتری آن‌ها را تکمیل کند:<ul class=\"mb-0\"><li>نام</li><li>نام خانوادگی</li><li>ایمیل</li><li>و همه فیلدهایی که در زبانه <b>نشانی‌ها</b> الزامی تعیین شده‌اند</li></ul>");

        builder.AddOrUpdate("Admin.Configuration.Settings.Icons")
            .Value("Icons")
            .Value("fa", "آیکون‌ها");

        prefix = "Admin.Configuration.Settings.Icons.";

        builder.AddOrUpdate(prefix + "Description")
            .Value("Choose which menu areas display icons and set their size and optional fallback icon. In My Account, icons are always displayed and only their size can be changed.")
            .Value("fa", "مشخص کنید در کدام بخش‌های منو آیکون نمایش داده شود و اندازه و آیکون جایگزین اختیاری آن را تنظیم کنید. در «حساب کاربری من»، آیکون‌ها همیشه نمایش داده می‌شوند و فقط اندازه آن‌ها قابل تغییر است.");

        prefix += "Fields.";

        builder.AddOrUpdate(prefix + "MainMenu")
            .Value("Main menu")
            .Value("fa", "منوی اصلی")
            .Hint("Icon defaults for the top navigation. A store override applies to all options in this menu area.")
            .Hint("fa", "پیش‌فرض‌های آیکون ناوبری بالای صفحه. تنظیم اختصاصی فروشگاه بر تمام گزینه‌های این بخش منو اعمال می‌شود.");

        builder.AddOrUpdate(prefix + "MainMenuDropdown")
            .Value("Main menu dropdowns")
            .Value("fa", "زیرمنوهای منوی اصلی")
            .Hint("Icon defaults for the standard main menu dropdowns. A store override applies to all options in this menu area.")
            .Hint("fa", "پیش‌فرض‌های آیکون زیرمنوهای استاندارد منوی اصلی. تنظیم اختصاصی فروشگاه بر تمام گزینه‌های این بخش منو اعمال می‌شود.");

        builder.AddOrUpdate(prefix + "OffCanvasMenu")
            .Value("Off-canvas menu")
            .Value("fa", "منوی کشویی کناری")
            .Hint("Icon defaults for the off-canvas menu and all its submenu levels. A store override applies to this entire menu area.")
            .Hint("fa", "پیش‌فرض‌های آیکون منوی کشویی کناری و همه سطوح زیرمنوی آن. تنظیم اختصاصی فروشگاه بر کل این بخش منو اعمال می‌شود.");

        builder.AddOrUpdate(prefix + "CategoryMenu")
            .Value("Category menu")
            .Value("fa", "منوی دسته‌بندی")
            .Hint("Icon defaults for the category navigation in the sidebar. A store override applies to all options in this menu area.")
            .Hint("fa", "پیش‌فرض‌های آیکون ناوبری دسته‌بندی در نوار کناری. تنظیم اختصاصی فروشگاه بر تمام گزینه‌های این بخش منو اعمال می‌شود.");

        builder.AddOrUpdate(prefix + "MyAccountIconSize")
            .Value("My Account icon size")
            .Value("fa", "اندازه آیکون حساب کاربری من")
            .Hint("Sets the icon size in My Account. This menu always displays its own icons.")
            .Hint("fa", "اندازه آیکون حساب کاربری من را مشخص می‌کند. این منو همیشه آیکون‌های خود را نمایش می‌دهد.");

        builder.AddOrUpdate(prefix + "DisplayIcons")
            .Value("Display icons")
            .Value("fa", "نمایش آیکون‌ها")
            .Hint("Shows entry icons in this menu area. Navigation controls remain visible.")
            .Hint("fa", "آیکون موارد را در این بخش منو نمایش می‌دهد. کنترل‌های ناوبری همچنان قابل مشاهده هستند.");

        builder.AddOrUpdate(prefix + "Size")
            .Value("Icon size")
            .Value("fa", "اندازه آیکون")
            .Hint("Default size for menu icons: 16px, 20px or 24px. A size configured on an individual icon takes precedence.")
            .Hint("fa", "اندازه پیش‌فرض آیکون‌های منو: 16px، 20px یا 24px. اندازه تنظیم‌شده برای هر آیکون اولویت دارد.");

        builder.AddOrUpdate(prefix + "FallbackIcon")
            .Value("Fallback icon")
            .Value("fa", "آیکون جایگزین")
            .Hint("Fills missing icons only in menu blocks that already contain at least one entry icon.")
            .Hint("fa", "فقط در بخش‌هایی از منو که حداقل یک مورد دارای آیکون دارند، آیکون‌های ناموجود را با آیکون جایگزین پر می‌کند.");
    }

    private static void MigrateCatalogResources(LocaleResourcesBuilder builder)
    {
        builder.AddOrUpdate("Admin.Common.ColorPalette.Color")
            .Value("Color")
            .Value("fa", "رنگ")
            .Hint("Define up to four colors for this attribute value. The colors are only displayed when the attribute's control type is set to swatches.")
            .Hint("fa", "برای این مقدار ویژگی حداکثر چهار رنگ تعریف کنید. رنگ‌ها فقط زمانی نمایش داده می‌شوند که نوع کنترل ویژگی روی نمونه‌های رنگ تنظیم شده باشد.");
        builder.Delete(
            "Admin.Catalog.Products.ProductVariantAttributes.Attributes.Values.Fields.ColorSquaresRgb",
            "Admin.Catalog.Products.ProductVariantAttributes.Attributes.Values.Fields.ColorSquaresRgb.Hint",
            "Admin.Catalog.Attributes.CheckoutAttributes.Values.Fields.Color",
            "Admin.Catalog.Attributes.CheckoutAttributes.Values.Fields.Color.Hint");
        builder.AddOrUpdate("Admin.Common.ColorPalette.AddColor")
            .Value("Add color")
            .Value("fa", "افزودن رنگ");
        builder.AddOrUpdate("Admin.Common.ColorPalette.RemoveColor")
            .Value("Remove this color field")
            .Value("fa", "حذف این فیلد رنگ");

        string prefix = "Admin.Catalog.Products.";

        builder.Delete(
            prefix + "Fields.Published.Hint",
            prefix + "Fields.QuantityUnit.Hint",
            prefix + "Fields.Weight.Hint",
            prefix + "Fields.Length.Hint",
            prefix + "Fields.Width.Hint",
            prefix + "Fields.Height.Hint",
            prefix + "Groups.RequiredProducts",
            prefix + "Groups.GiftCard",
            prefix + "Groups.Subscription",
            prefix + "Availability.From",
            prefix + "Availability.To");

        builder.AddOrUpdate(prefix + "Fields.HomePageDisplayOrder")
            .Value("Homepage display order")
            .Value("fa", "ترتیب نمایش در صفحه اصلی");
        builder.AddOrUpdate(prefix + "Fields.DisplayOrder")
            .Value("General sort priority")
            .Value("fa", "اولویت کلی مرتب‌سازی")
            .Hint("Specifies the order in which associated products of a grouped product are displayed. In addition, this setting determines the order of hits in the search, if sort by recommendation is enabled in the search settings. Lower values are displayed first.")
            .Hint("fa", "ترتیب نمایش محصولات وابسته به محصول گروهی را مشخص می‌کند. همچنین اگر مرتب‌سازی بر اساس پیشنهاد در تنظیمات جستجو فعال باشد، ترتیب نتایج جستجو را تعیین می‌کند. مقادیر کمتر ابتدا نمایش داده می‌شوند.");
        builder.AddOrUpdate(prefix + "Groups.Restrictions")
            .Value("Publication and availability")
            .Value("fa", "انتشار و دسترسی");
        builder.AddOrUpdate(prefix + "Fields.Availability")
            .Value("Availability")
            .Value("fa", "دسترسی")
            .Hint("Limits product availability to this period. Leave either field empty to leave that boundary unrestricted.")
            .Hint("fa", "دسترسی به محصول را به این بازه محدود می‌کند. برای نامحدود بودن هر یک از مرزهای بازه، فیلد مربوطه را خالی بگذارید.");
        builder.AddOrUpdate(prefix + "Groups.Taxes")
            .Value("Taxes")
            .Value("fa", "مالیات‌ها");
        builder.AddOrUpdate(prefix + "Groups.SalesOptions")
            .Value("Sales options")
            .Value("fa", "گزینه‌های فروش");
        builder.AddOrUpdate(prefix + "Groups.SalesOptions.Info")
            .Value("Specify whether additional items must be ordered with this product or whether it is sold as a gift card or subscription. Enable an option to show its settings.")
            .Value("fa", "مشخص کنید آیا باید کالاهای دیگری همراه این محصول سفارش داده شوند یا محصول به‌عنوان کارت هدیه یا اشتراک فروخته می‌شود. برای نمایش تنظیمات هر گزینه آن را فعال کنید.");
        builder.AddOrUpdate(prefix + "Groups.Shipping")
            .Value("Shipping, dimensions and units")
            .Value("fa", "ارسال، ابعاد و واحدها");
        builder.AddOrUpdate(prefix + "Groups.Shipping.Info")
            .Value("The quantity unit specifies how product quantities are labeled in the shop, for example as pieces, packs or pairs. It appears alongside the quantity when ordering and in the cart. Weight and dimensions can affect shipping costs, depending on the shipping provider, and are displayed on the product page when the corresponding catalog settings are enabled.")
            .Value("fa", "واحد فروش مشخص می‌کند تعداد محصولات در فروشگاه چگونه نمایش داده شود؛ مانند عدد، بسته یا جفت. این واحد هنگام سفارش و در سبد خرید کنار تعداد نمایش داده می‌شود. وزن و ابعاد بسته به ارائه‌دهنده ارسال می‌توانند بر هزینه ارسال اثر بگذارند و در صورت فعال بودن تنظیمات مربوطه در کاتالوگ، در صفحه محصول نمایش داده می‌شوند.");

        builder.AddOrUpdate(prefix + "Fields.AllowCustomerReviews")
            .Value("Allow customer reviews")
            .Value("fa", "اجازه ثبت نظر مشتریان")
            .Hint("Allows customers to review this product. To display reviews on the product page, enable 'On the product detail page' under 'Show reviews…' in the catalog settings.")
            .Hint("fa", "به مشتریان اجازه می‌دهد درباره این محصول نظر ثبت کنند. برای نمایش نظرات در صفحه محصول، گزینه «در صفحه جزئیات محصول» را در بخش «نمایش نظرات…» تنظیمات کاتالوگ فعال کنید.");

        builder.AddOrUpdate(prefix + "Fields.Condition")
            .Value("Item condition")
            .Value("fa", "وضعیت کالا")
            .Hint("Condition of the goods offered, e.g. new, used or refurbished. Used for structured product data and supported product exports. Display in the shop is controlled by the catalog settings.")
            .Hint("fa", "وضعیت کالای عرضه‌شده مانند نو، کارکرده یا بازسازی‌شده. در داده‌های ساختاریافته محصول و خروجی‌های پشتیبانی‌شده محصول استفاده می‌شود. نمایش آن در فروشگاه از تنظیمات کاتالوگ کنترل می‌شود.");
        builder.AddOrUpdate(prefix + "Fields.CountryOfOriginId")
            .Value("Country of origin")
            .Value("fa", "کشور مبدأ")
            .Hint("Country of origin of the goods. This information is available to integrations and exports. It does not determine tax or shipping costs in the standard implementation.")
            .Hint("fa", "کشور مبدأ کالا. این اطلاعات در یکپارچه‌سازی‌ها و خروجی‌ها در دسترس است و در پیاده‌سازی استاندارد، مالیات یا هزینه ارسال را تعیین نمی‌کند.");
        builder.AddOrUpdate(prefix + "Fields.IsTaxExempt")
            .Value("Exempt from VAT")
            .Value("fa", "معاف از مالیات بر ارزش افزوده")
            .Hint("No VAT is calculated for this product during checkout.")
            .Hint("fa", "در نهایی‌سازی سفارش، مالیات بر ارزش افزوده برای این محصول محاسبه نمی‌شود.");
        builder.AddOrUpdate(prefix + "Fields.TaxCategory")
            .Value("Tax category")
            .Value("fa", "دسته مالیاتی")
            .Hint("Select the product's tax category. The tax provider determines the applicable rate based on this category and the tax address.")
            .Hint("fa", "دسته مالیاتی محصول را انتخاب کنید. ارائه‌دهنده مالیات، نرخ قابل اعمال را بر اساس این دسته و نشانی مالیاتی تعیین می‌کند.");
        builder.AddOrUpdate(prefix + "Fields.IsEsd")
            .Value("Electronically supplied service")
            .Value("fa", "خدمت ارائه‌شده به‌صورت الکترونیکی")
            .Hint("When EU VAT handling is enabled, the billing address is used as the tax address for EU consumers. This setting does not enable downloadable products.")
            .Hint("fa", "هنگام فعال بودن محاسبه مالیات بر ارزش افزوده اتحادیه اروپا، نشانی صورتحساب به‌عنوان نشانی مالیاتی مصرف‌کنندگان اتحادیه اروپا استفاده می‌شود. این تنظیم محصولات دانلودی را فعال نمی‌کند.");
        builder.AddOrUpdate(prefix + "Fields.RequireOtherProducts")
            .Value("Additional products must be ordered")
            .Value("fa", "سفارش محصولات اضافی الزامی است")
            .Hint("The selected additional products must be ordered together with this product. Enable automatic addition to add them to the cart automatically.")
            .Hint("fa", "محصولات اضافی انتخاب‌شده باید همراه این محصول سفارش داده شوند. برای افزودن خودکار آن‌ها به سبد خرید، گزینه افزودن خودکار را فعال کنید.");
        builder.AddOrUpdate(prefix + "Fields.RequiredProductIds")
            .Value("Required product IDs")
            .Value("fa", "شناسه محصولات الزامی")
            .Hint("Select the products that must be ordered together with this product. Ensure they are available to customers; otherwise, this product cannot be added to the cart. Avoid circular dependencies.")
            .Hint("fa", "محصولاتی را انتخاب کنید که باید همراه این محصول سفارش داده شوند. مطمئن شوید برای مشتریان در دسترس هستند؛ در غیر این صورت این محصول به سبد خرید افزوده نمی‌شود. از وابستگی دوری جلوگیری کنید.");
        builder.AddOrUpdate(prefix + "Fields.IsGiftCard")
            .Value("Sell as a gift card")
            .Value("fa", "فروش به‌عنوان کارت هدیه")
            .Hint("A gift card is created when this product is ordered. The gift card type determines whether it is virtual or physical.")
            .Hint("fa", "هنگام سفارش این محصول، کارت هدیه ایجاد می‌شود. نوع کارت هدیه مشخص می‌کند مجازی است یا فیزیکی.");
        builder.AddOrUpdate(prefix + "Fields.IsRecurring")
            .Value("Sell as a subscription")
            .Value("fa", "فروش به‌عنوان اشتراک")
            .Hint("Enables recurring payments for this product. Set the billing interval and number of cycles below. Requires a payment method that supports recurring payments.")
            .Hint("fa", "پرداخت‌های دوره‌ای را برای این محصول فعال می‌کند. فاصله پرداخت و تعداد دوره‌ها را در پایین تنظیم کنید. به روش پرداختی نیاز دارد که از پرداخت دوره‌ای پشتیبانی کند.");
        builder.AddOrUpdate(prefix + "Fields.IsShipEnabled")
            .Value("Shipping required")
            .Value("fa", "نیاز به ارسال")
            .Hint("Enable if this product must be shipped. The product is included in shipping calculations. When disabled, delivery times are hidden in the shop. The quantity unit is independent of this setting.")
            .Hint("fa", "اگر محصول باید ارسال شود، این گزینه را فعال کنید. محصول در محاسبات ارسال لحاظ می‌شود. در صورت غیرفعال بودن، زمان‌های تحویل در فروشگاه پنهان می‌شوند. واحد فروش مستقل از این تنظیم است.");

        builder.AddOrUpdate("Admin.Catalog.Categories.Fields.PageSizeOptions")
            .Value("Page size options")
            .Value("fa", "گزینه‌های اندازه صفحه")
            .Hint("Specify the page sizes customers can select in this category's product list. Leave empty to use the page sizes from the catalog settings.")
            .Hint("fa", "اندازه‌های صفحه قابل انتخاب برای مشتریان را در فهرست محصولات این دسته مشخص کنید. برای استفاده از اندازه‌های صفحه تنظیمات کاتالوگ، خالی بگذارید.");

        builder.AddOrUpdate("Admin.Catalog.Manufacturers.Fields.PageSizeOptions")
            .Value("Page size options")
            .Value("fa", "گزینه‌های اندازه صفحه")
            .Hint("Specify the page sizes customers can select in this manufacturer's product list. Leave empty to use the page sizes from the catalog settings.")
            .Hint("fa", "اندازه‌های صفحه قابل انتخاب برای مشتریان را در فهرست محصولات این برند مشخص کنید. برای استفاده از اندازه‌های صفحه تنظیمات کاتالوگ، خالی بگذارید.");

        builder.AddOrUpdate(prefix + "Fields.AllowedQuantities")
            .Value("Custom quantities")
            .Value("fa", "تعدادهای سفارشی")
            .Hint("Specify the order quantities customers can select for this product. If this field is populated, the minimum, maximum and step settings are ignored.")
            .Hint("fa", "تعدادهای سفارش قابل انتخاب برای مشتریان را برای این محصول مشخص کنید. اگر این فیلد مقدار داشته باشد، تنظیمات حداقل، حداکثر و گام تعداد نادیده گرفته می‌شوند.");

        builder.AddOrUpdate(prefix + "Deleted")
            .Value("The product was moved to the recycle bin.")
            .Value("fa", "محصول به سطل بازیافت منتقل شد.");

        builder.AddOrUpdate("ActivityLog.DeleteProduct")
            .Value("Product ('{0}') has been moved to the recycle bin")
            .Value("fa", "محصول («{0}») به سطل بازیافت منتقل شد.");

        #region product legal info

        builder.AddOrUpdate("Products.ShippingInfo")
            .Value("plus shipping")
            .Value("fa", "به‌علاوه هزینه ارسال");

        builder.AddOrUpdate("Products.ShippingInfoUrl")
            .Value("plus <a href=\"{0}\">shipping</a>")
            .Value("fa", "به‌علاوه <a href=\"{0}\">هزینه ارسال</a>");

        builder.AddOrUpdate("Products.ShippingInfoWithSurcharge")
            .Value("plus shipping and a <b>{0}</b> shipping surcharge")
            .Value("fa", "به‌علاوه هزینه ارسال و <b>{0}</b> هزینه اضافی ارسال");

        builder.AddOrUpdate("Products.ShippingInfoUrlWithSurcharge")
            .Value("plus <a href=\"{0}\">shipping</a> and a <b>{1}</b> shipping surcharge")
            .Value("fa", "به‌علاوه <a href=\"{0}\">هزینه ارسال</a> و <b>{1}</b> هزینه اضافی ارسال");

        builder.AddOrUpdate("Products.ShippingSurchargeInfo")
            .Value("plus <b>{0}</b> shipping surcharge")
            .Value("fa", "به‌علاوه <b>{0}</b> هزینه اضافی ارسال");

        builder.AddOrUpdate("Products.FreeShippingInfo")
            .Value("free shipping")
            .Value("fa", "ارسال رایگان");

        builder.AddOrUpdate("Products.TaxLegalInfo")
            .Value("Prices {0}")
            .Value("fa", "قیمت‌ها {0}");

        builder.AddOrUpdate("Common.AdditionalShippingSurcharge")
            .Value("Plus <b>{0}</b> shipping surcharge")
            .Value("fa", "به‌علاوه <b>{0}</b> هزینه اضافی ارسال");

        builder.AddOrUpdate("Admin.Configuration.Settings.Catalog.LegalInfoInProductDetail")
            .Value("Legal information on product page")
            .Value("fa", "اطلاعات قانونی در صفحه محصول")
            .Hint("Specifies which tax and shipping cost notes are displayed on the product page. If nothing is selected, no note is displayed. An additional shipping charge is always displayed.")
            .Hint("fa", "مشخص می‌کند کدام توضیحات مالیات و هزینه ارسال در صفحه محصول نمایش داده شوند. اگر هیچ موردی انتخاب نشود، توضیحی نمایش داده نمی‌شود. هزینه اضافی ارسال همیشه نمایش داده می‌شود.");

        builder.AddOrUpdate("Admin.Configuration.Settings.Catalog.LegalInfoInLists")
            .Value("Legal information in product lists")
            .Value("fa", "اطلاعات قانونی در فهرست محصولات")
            .Hint("Specifies which tax and shipping cost notes are displayed in the list view and in the product comparison. If nothing is selected, no note is displayed.")
            .Hint("fa", "مشخص می‌کند کدام توضیحات مالیات و هزینه ارسال در نمای فهرست و مقایسه محصولات نمایش داده شوند. اگر هیچ موردی انتخاب نشود، توضیحی نمایش داده نمی‌شود.");

        builder.AddOrUpdate("Enums.ProductLegalInfo.Tax")
            .Value("Tax note (incl./excl. VAT)")
            .Value("fa", "توضیح مالیات (با/بدون مالیات بر ارزش افزوده)");
        builder.AddOrUpdate("Enums.ProductLegalInfo.Shipping")
            .Value("Shipping cost note")
            .Value("fa", "توضیح هزینه ارسال");

        prefix = "Admin.Configuration.Settings.Tax.";

        builder.Delete(
            "Tax.LegalInfoProductDetail",
            "Tax.LegalInfoProductDetail2",
            "Tax.LegalInfoShort",
            "Tax.LegalInfoShort2",
            "Tax.LegalInfoShort3",
            prefix + "ShowLegalHintsInProductDetails",
            prefix + "ShowLegalHintsInProductDetails.Hint",
            prefix + "ShowLegalHintsInProductList",
            prefix + "ShowLegalHintsInProductList.Hint",
            prefix + "ShowLegalHintsInProductGrid",
            prefix + "ShowLegalHintsInProductGrid.Hint");

        #endregion

        builder.AddOrUpdate("Products.EmailAFriend.LoginNote")
            .Value("Please log in to use this function. <a href=\"{0}\" rel=\"nofollow\">Login now</a>")
            .Value("fa", "برای استفاده از این قابلیت وارد حساب خود شوید. <a href=\"{0}\" rel=\"nofollow\">ورود به حساب</a>");

        prefix = "Admin.Catalog.Products.";

        builder.AddOrUpdate(prefix + "ProductVariantAttributes.AttributeCombinations.SelectAttributes")
            .Value("Set the attributes for the combination.")
            .Value("fa", "ویژگی‌های ترکیب را مشخص کنید.");

        builder.AddOrUpdate("Admin.Catalog.Attributes.ProductAttributes.Fields.ExportMappings.Note")
            .Value("Define the mapping of attribute values to export fields according to the following pattern: <b>&lt;Format prefix&gt;:&lt;Export field name&gt;</b>."
            + " For example, <b>gmc:color</b> exports the attribute values for colors to the <b>color</b> field during"
            + " the Google Merchant Center export and <b>channable:color</b> exports them to the Channable export."
            + " Theses mappings are only apply when exporting attribute combinations.")
            .Value("fa", "نگاشت مقادیر ویژگی‌ها به فیلدهای خروجی را طبق الگوی زیر تعریف کنید: <b>&lt;پیشوند قالب&gt;:&lt;نام فیلد خروجی&gt;</b>. برای مثال، <b>gmc:color</b> مقادیر ویژگی رنگ را هنگام خروجی Google Merchant Center به فیلد <b>color</b> منتقل می‌کند و <b>channable:color</b> آن‌ها را به خروجی Channable منتقل می‌کند. این نگاشت‌ها فقط هنگام خروجی گرفتن از ترکیب ویژگی‌ها اعمال می‌شوند.");
    }

    private static void MigrateThemeResources(LocaleResourcesBuilder builder)
    {
        builder.AddOrUpdate("Admin.Common.Icons")
            .Value("Icons")
            .Value("fa", "آیکون‌ها");

        string prefix = "Admin.System.Maintenance.Icons.";

        builder.AddOrUpdate(prefix + "Title")
            .Value("Migrate icons")
            .Value("fa", "مهاجرت آیکون‌ها");
        builder.AddOrUpdate(prefix + "Start")
            .Value("Start migration")
            .Value("fa", "شروع مهاجرت");
        builder.AddOrUpdate(prefix + "Hint")
            .Value("Converts legacy Font Awesome icons in menus and HTML content to the new icon format. Already migrated icons remain unchanged. Migration usually takes just a few seconds, but may take several minutes for large datasets. Keep this page open until the migration finishes. Logs of automatic and manual migrations are available in App_Data/Logs (icon-migration-*).")
            .Value("fa", "آیکون‌های قدیمی Font Awesome در منوها و محتوای HTML را به قالب جدید آیکون تبدیل می‌کند. آیکون‌هایی که قبلاً مهاجرت کرده‌اند بدون تغییر می‌مانند. مهاجرت معمولاً چند ثانیه طول می‌کشد، اما برای مجموعه داده‌های بزرگ ممکن است چند دقیقه زمان ببرد. تا پایان مهاجرت این صفحه را باز نگه دارید. گزارش‌های مهاجرت خودکار و دستی در App_Data/Logs (icon-migration-*) در دسترس هستند.");
        builder.AddOrUpdate(prefix + "Started")
            .Value("Icon migration is running…")
            .Value("fa", "مهاجرت آیکون‌ها در حال اجراست…");
        builder.AddOrUpdate(prefix + "Completed")
            .Value("Completed: {0} records checked, {1} icons migrated, {2} icons not migrated.")
            .Value("fa", "تکمیل شد: {0} رکورد بررسی شد، {1} آیکون مهاجرت کرد، {2} آیکون مهاجرت نکرد.");
        builder.AddOrUpdate(prefix + "Failed")
            .Value("The migration could not be started or the connection was interrupted. You can start it again.")
            .Value("fa", "شروع مهاجرت ممکن نشد یا اتصال قطع شد. می‌توانید دوباره آن را آغاز کنید.");
        builder.AddOrUpdate(prefix + "Migrated")
            .Value("Migrated")
            .Value("fa", "مهاجرت‌شده");
        builder.AddOrUpdate(prefix + "Warning")
            .Value("Warning")
            .Value("fa", "هشدار");
        builder.AddOrUpdate(prefix + "NotMigrated")
            .Value("Not migrated")
            .Value("fa", "مهاجرت‌نشده");
        builder.AddOrUpdate(prefix + "Columns.Entity")
            .Value("Entity")
            .Value("fa", "موجودیت");
        builder.AddOrUpdate(prefix + "Columns.RecordId")
            .Value("Record ID")
            .Value("fa", "شناسه رکورد");
        builder.AddOrUpdate(prefix + "Columns.Field")
            .Value("Field")
            .Value("fa", "فیلد");
        builder.AddOrUpdate(prefix + "Columns.Message")
            .Value("Message")
            .Value("fa", "پیام");
        builder.AddOrUpdate(prefix + "Columns.NewValue")
            .Value("New icon value")
            .Value("fa", "مقدار جدید آیکون");

        builder.AddOrUpdate("Enums.QuantizationMethod.Octree")
            .Value("Hexadecatree (formerly Octree)")
            .Value("fa", "درخت شانزده‌شاخه (قبلاً Octree)");
        builder.AddOrUpdate("Enums.JpegColorType.YCbCrRatio422")
            .Value("YCbCr 4:2:2")
            .Value("fa", "YCbCr 4:2:2");
        builder.AddOrUpdate("Enums.JpegColorType.YCbCrRatio411")
            .Value("YCbCr 4:1:1")
            .Value("fa", "YCbCr 4:1:1");
        builder.AddOrUpdate("Enums.JpegColorType.YCbCrRatio410")
            .Value("YCbCr 4:1:0")
            .Value("fa", "YCbCr 4:1:0");
        builder.AddOrUpdate("Admin.Configuration.Settings.Media.GifQuantizationMethod")
            .Value("GIF palette quantization")
            .Value("fa", "کوانتیزه‌سازی پالت GIF");

        builder.AddOrUpdate("Admin.Configuration.Settings.Media.JpegColorType")
            .Value("JPEG color type")
            .Value("fa", "نوع رنگ JPEG")
            .Hint("Leave empty for automatic selection.")
            .Hint("fa", "برای انتخاب خودکار خالی بگذارید.");
        builder.AddOrUpdate("Admin.Configuration.Settings.Media.PngQuantizationMethod")
            .Value("PNG palette quantization")
            .Value("fa", "کوانتیزه‌سازی پالت PNG")
            .Hint("Only affects palette-based PNG images. Has no effect on RGB or RGBA images.")
            .Hint("fa", "فقط بر تصاویر PNG مبتنی بر پالت اثر می‌گذارد و بر تصاویر RGB یا RGBA اثری ندارد.");

        builder.AddOrUpdate("Admin.IconBrowser.SelectSource")
            .Value("Select source")
            .Value("fa", "انتخاب منبع")
            .Hint("Select an icon source")
            .Hint("fa", "یک منبع آیکون انتخاب کنید.");
        builder.AddOrUpdate("Admin.IconBrowser.Kits")
            .Value("Kits")
            .Value("fa", "مجموعه‌ها");
        builder.AddOrUpdate("Admin.IconBrowser.Libraries")
            .Value("Libraries")
            .Value("fa", "کتابخانه‌ها");
        builder.AddOrUpdate("Admin.IconBrowser.KitTitle")
            .Value("Kit: {0}")
            .Value("fa", "مجموعه: {0}");
        builder.AddOrUpdate("Admin.IconBrowser.LibraryTitle")
            .Value("Library: {0}")
            .Value("fa", "کتابخانه: {0}");
        builder.AddOrUpdate("Admin.IconBrowser.Icon")
            .Value("Icon")
            .Value("fa", "آیکون");
        builder.AddOrUpdate("Admin.IconBrowser.Search")
            .Value("Search icons")
            .Value("fa", "جستجوی آیکون‌ها");
        builder.AddOrUpdate("Admin.IconBrowser.Size")
            .Value("Size")
            .Value("fa", "اندازه");
        builder.Delete("Admin.IconBrowser.Color", "Admin.IconBrowser.FlipHorizontal", "Admin.IconBrowser.FlipVertical", "Admin.IconBrowser.Rotation", "Admin.IconBrowser.Animation", "Admin.IconBrowser.StrokeWidth", "Admin.IconBrowser.NoAnimation");

        builder.AddOrUpdate("Admin.Catalog.Categories.Fields.Icon")
            .Value("Icon")
            .Value("fa", "آیکون")
            .Hint("The icon appears in the category navigation, in the main menu including dropdowns, in the mobile menu and in the category tree in the administration.")
            .Hint("fa", "آیکون در ناوبری دسته‌بندی، منوی اصلی و زیرمنوها، منوی موبایل و درخت دسته‌بندی پنل مدیریت نمایش داده می‌شود.");

        builder.AddOrUpdate("Admin.Design.Color")
            .Value("Color")
            .Value("fa", "رنگ");
        builder.AddOrUpdate("Admin.Design.Opacity")
            .Value("Opacity")
            .Value("fa", "شفافیت");
        builder.AddOrUpdate("Admin.Design.FlipHorizontal")
            .Value("Flip horizontally")
            .Value("fa", "وارونه‌سازی افقی");
        builder.AddOrUpdate("Admin.Design.FlipVertical")
            .Value("Flip vertically")
            .Value("fa", "وارونه‌سازی عمودی");
        builder.AddOrUpdate("Admin.Design.Rotation")
            .Value("Rotation")
            .Value("fa", "چرخش");
        builder.AddOrUpdate("Admin.Design.Animation")
            .Value("Animation")
            .Value("fa", "پویانمایی");
        builder.AddOrUpdate("Admin.Design.StrokeWidth")
            .Value("Stroke width")
            .Value("fa", "ضخامت خط");
        builder.AddOrUpdate("Admin.Design.NoAnimation")
            .Value("No animation")
            .Value("fa", "بدون پویانمایی");
        builder.AddOrUpdate("Admin.IconBrowser.Options")
            .Value("Icon options")
            .Value("fa", "گزینه‌های آیکون");
        builder.AddOrUpdate("Admin.IconBrowser.External")
            .Value("provided by a module")
            .Value("fa", "ارائه‌شده توسط ماژول");

        builder.AddOrUpdate("Admin.Themes.Info.Flex")
            .Value("A clean, versatile storefront with bright surfaces, clear typography and a product-focused layout. The flexible foundation for the Flex theme family.")
            .Value("fa", "فروشگاهی ساده و انعطاف‌پذیر با سطوح روشن، تایپوگرافی خوانا و چیدمان متمرکز بر محصول؛ پایه انعطاف‌پذیر خانواده قالب‌های Flex.");
        builder.AddOrUpdate("Admin.Themes.Info.FlexBlack")
            .Value("A distinctive boxed storefront with slim Barlow Semi Condensed typography, a black service bar and layered graphite navigation. Crisp white content and soft neutral panels create a restrained, contemporary contrast.")
            .Value("fa", "فروشگاهی با چیدمان قاب‌دار، قلم باریک Barlow Semi Condensed، نوار خدمات مشکی و ناوبری خاکستری گرافیتی چندلایه. محتوای سفید و پنل‌های خنثی ملایم تضادی مدرن و متعادل ایجاد می‌کنند.");
        builder.AddOrUpdate("Admin.Themes.Info.FlexBlue")
            .Value("A signature all-blue header, crisp white product surfaces and warm orange actions. Soft blue details and a deep navy footer give this classic a clear, contemporary feel.")
            .Value("fa", "سربرگ تمام‌آبی، سطوح سفید محصولات و دکمه‌های نارنجی گرم. جزئیات آبی ملایم و پانوشت سرمه‌ای عمیق به این قالب کلاسیک ظاهری مدرن می‌دهند.");
        builder.AddOrUpdate("Admin.Themes.Info.FlexSorbet")
            .Value("A fresh editorial palette of aubergine, lime and mint on warm porcelain, with expressive serif headings.")
            .Value("fa", "ترکیب رنگی تازه با بنفش بادمجانی، سبز لیمویی و نعنایی روی زمینه چینی گرم و تیترهای سریف برجسته.");
        builder.AddOrUpdate("Admin.Themes.Info.FlexTidal")
            .Value("Atlantic ink, vivid coral and glacial blue. Crisp typography, clean geometry and bright product surfaces.")
            .Value("fa", "ترکیب سرمه‌ای اقیانوسی، مرجانی زنده و آبی یخی؛ تایپوگرافی واضح، هندسه ساده و سطوح روشن محصولات.");
        builder.AddOrUpdate("Admin.Themes.Info.FlexAfterglow")
            .Value("Graphite nights with electric mint, soft orchid and apricot accents. A calm dark canvas with luminous details.")
            .Value("fa", "زمینه تیره گرافیتی با جزئیات نعنایی درخشان، ارکیده‌ای ملایم و زردآلویی؛ فضایی تیره و آرام با جزئیات نورانی.");
        builder.AddOrUpdate("Admin.Themes.Info.FlexLumen")
            .Value("A bright white canvas with iris-blue actions, soft lavender surfaces and petrol accents. Familiar, airy and quietly modern.")
            .Value("fa", "زمینه سفید روشن با دکمه‌های آبی زنبقی، سطوح یاسی ملایم و جزئیات آبی نفتی؛ آشنا، خلوت و مدرن.");
        builder.AddOrUpdate("Admin.Themes.Info.FlexRiso")
            .Value("Inspired by risograph prints: cobalt ink, fluorescent pink and sunflower yellow on bright white paper. Condensed DIN-style headings and playful off-register accents.")
            .Value("fa", "الهام‌گرفته از چاپ ریزوگراف: آبی کبالت، صورتی فلورسنت و زرد آفتابگردانی بر زمینه سفید روشن. تیترهای فشرده به سبک DIN و جزئیات بازیگوشانه با جابه‌جایی چاپ.");

        builder.AddOrUpdate("Admin.Configuration.Themes.Option.KeepSassCompilerInMemory")
            .Value("Keep Sass compiler in memory")
            .Value("fa", "نگهداری کامپایلر Sass در حافظه")
            .Hint("Recommended while actively editing Sass files or changing theme variables in the admin area. Keeping the Dart Sass compiler running speeds up repeated compilations but uses additional memory. Otherwise, leave this disabled; an unused compiler is stopped after a short idle period.")
            .Hint("fa", "هنگام ویرایش فعال فایل‌های Sass یا تغییر متغیرهای قالب در پنل مدیریت توصیه می‌شود. فعال نگه داشتن کامپایلر Dart Sass سرعت کامپایل‌های تکراری را افزایش می‌دهد اما حافظه بیشتری مصرف می‌کند. در غیر این صورت گزینه را غیرفعال نگه دارید؛ کامپایلر بدون استفاده پس از مدت کوتاهی متوقف می‌شود.");

        builder.Delete(
            "Admin.Configuration.Settings.Performance.KeepSassCompilerInMemory",
            "Admin.Configuration.Settings.Performance.KeepSassCompilerInMemory.Hint");
    }

    private static void MigrateCheckoutResources(LocaleResourcesBuilder builder)
    {
        builder.AddOrUpdate("ShoppingCart.Mini.EmptyCart.Info")
            .Value("You have not added any product to your cart yet. Use the {0} icon to add a product to your cart.")
            .Value("fa", "هنوز محصولی به سبد خرید اضافه نکرده‌اید. با استفاده از آیکون {0} محصولی به سبد خرید اضافه کنید.");
        builder.AddOrUpdate("ShoppingCart.Mini.EmptyWishlist.Info")
            .Value("You have not added any product to your wishlist yet. Use the {0} icon to add a product to your wishlist.")
            .Value("fa", "هنوز محصولی به علاقه‌مندی‌ها اضافه نکرده‌اید. با استفاده از آیکون {0} محصولی به علاقه‌مندی‌ها اضافه کنید.");
        builder.AddOrUpdate("ShoppingCart.Mini.EmptyCompare.Info")
            .Value("You have not added any product to your compare list yet. Use the {0} icon to add a product to your compare list.")
            .Value("fa", "هنوز محصولی به فهرست مقایسه اضافه نکرده‌اید. با استفاده از آیکون {0} محصولی به فهرست مقایسه اضافه کنید.");

        builder.Delete(
            "Admin.Orders.Products.AddNew.UnitPriceInclTax.Hint",
            "Admin.Orders.Products.AddNew.UnitPriceExclTax.Hint",
            "Admin.Orders.Products.AddNew.SubTotalInclTax.Hint",
            "Admin.Orders.Products.AddNew.SubTotalExclTax.Hint",
            "Admin.Orders.Products.Edit",
            "Admin.Orders.Products.Edit.InclTax",
            "Admin.Orders.Products.Edit.ExclTax",
            "Admin.Orders.Fields.OrderShippingInclTax.Hint",
            "Admin.Orders.Fields.OrderSubTotalDiscountInclTax.Hint",
            "Admin.Orders.Fields.OrderSubtotalInclTax.Hint",
            "Admin.Orders.Fields.OrderShippingExclTax.Hint",
            "Admin.Orders.Fields.OrderSubTotalDiscountExclTax.Hint",
            "Admin.Orders.Fields.OrderSubtotalExclTax.Hint");

        builder.AddOrUpdate("Admin.Orders.Products.AddNew.UnitPriceInclTax")
            .Value("Unit price")
            .Value("fa", "قیمت واحد");
        builder.AddOrUpdate("Admin.Orders.Products.AddNew.UnitPriceExclTax")
            .Value("Unit price")
            .Value("fa", "قیمت واحد");
        builder.AddOrUpdate("Admin.Orders.Products.AddNew.SubTotalInclTax")
            .Value("Total")
            .Value("fa", "جمع کل");
        builder.AddOrUpdate("Admin.Orders.Products.AddNew.SubTotalExclTax")
            .Value("Total")
            .Value("fa", "جمع کل");

        builder.AddOrUpdate("Admin.Orders.Fields.Edit.InclTax")
            .Value("{0} gross")
            .Value("fa", "{0} با مالیات");
        builder.AddOrUpdate("Admin.Orders.Fields.Edit.ExclTax")
            .Value("{0} net")
            .Value("fa", "{0} بدون مالیات");
        builder.AddOrUpdate("Admin.Common.TaxPercent")
            .Value("tax %")
            .Value("fa", "درصد مالیات");

        builder.AddOrUpdate("Admin.Orders.Fields.OrderShippingInclTax")
            .Value("Order shipping (gross)")
            .Value("fa", "هزینه ارسال سفارش (با مالیات)");
        builder.AddOrUpdate("Admin.Orders.Fields.OrderShippingExclTax")
            .Value("Order shipping (net)")
            .Value("fa", "هزینه ارسال سفارش (بدون مالیات)");

        builder.AddOrUpdate("Admin.Orders.Fields.OrderSubTotalDiscountInclTax")
            .Value("Order subtotal discount (gross)")
            .Value("fa", "تخفیف جمع جزء سفارش (با مالیات)");
        builder.AddOrUpdate("Admin.Orders.Fields.OrderSubTotalDiscountExclTax")
            .Value("Order subtotal discount (net)")
            .Value("fa", "تخفیف جمع جزء سفارش (بدون مالیات)");

        builder.AddOrUpdate("Admin.Orders.Fields.OrderSubtotalInclTax")
            .Value("Order subtotal (gross)")
            .Value("fa", "جمع جزء سفارش (با مالیات)");
        builder.AddOrUpdate("Admin.Orders.Fields.OrderSubtotalExclTax")
            .Value("Order subtotal (net)")
            .Value("fa", "جمع جزء سفارش (بدون مالیات)");

        builder.AddOrUpdate("Admin.Orders.Products.Total")
            .Value("fa", "جمع کل");

        builder.AddOrUpdate("Admin.Common.TaxCalculator.Enable")
            .Value("Enable automatic gross-to-net conversion")
            .Value("fa", "فعال‌سازی تبدیل خودکار مبلغ با مالیات به بدون مالیات");

        builder.AddOrUpdate("Admin.Common.TaxCalculator.Disable")
            .Value("Disable automatic gross-to-net conversion")
            .Value("fa", "غیرفعال‌سازی تبدیل خودکار مبلغ با مالیات به بدون مالیات");

        builder.AddOrUpdate("Admin.Common.TaxCalculator.NoCalculation")
            .Value("An automatic gross-to-net conversion is not possible (e.g. due to varying tax rates).")
            .Value("fa", "تبدیل خودکار مبلغ با مالیات به بدون مالیات ممکن نیست (برای مثال به دلیل تفاوت نرخ‌های مالیات).");

        builder.AddOrUpdate("ReturnCase.WithdrawEntireOrder")
            .Value("I want to withdraw the contract for the entire order:")
            .Value("fa", "می‌خواهم قرارداد کل سفارش را لغو کنم:");
        builder.AddOrUpdate("ReturnCase.WithdrawItems")
            .Value("I want to withdraw the contract for the following items:")
            .Value("fa", "می‌خواهم قرارداد اقلام زیر را لغو کنم:");

        builder.AddOrUpdate("ReturnCase.ReturnEntireOrder")
            .Value("I want to return the entire order:")
            .Value("fa", "می‌خواهم کل سفارش را مرجوع کنم:");
        builder.AddOrUpdate("ReturnCase.ReturnItems")
            .Value("I want to return the following items:")
            .Value("fa", "می‌خواهم اقلام زیر را مرجوع کنم:");

        builder.AddOrUpdate("Order.PlaceOrderError")
            .Value("The order could not be completed due to an unexpected error. Customer ID: {0}.")
            .Value("fa", "به دلیل خطای غیرمنتظره، تکمیل سفارش ممکن نشد. شناسه مشتری: {0}.");

        builder.AddOrUpdate("Order.LifecycleConflict")
            .Value("The order has changed or another operation is in progress. Refresh the order and try again.")
            .Value("fa", "سفارش تغییر کرده یا عملیات دیگری در حال انجام است. سفارش را دوباره دریافت کنید و سپس تلاش کنید.");

        builder.AddOrUpdate("Order.AlreadyExists")
            .Value("The order has already been created. Customer ID: {0}.")
            .Value("fa", "سفارش قبلاً ایجاد شده است. شناسه مشتری: {0}.");

        string prefix = "Admin.Configuration.Payment.Methods.";

        builder.AddOrUpdate(prefix + "NoMatchingCartHash")
            .Value("Cannot recover order. The current cart hash {0} does not match the original cart hash {1}.")
            .Value("fa", "بازیابی سفارش ممکن نیست. هش فعلی سبد خرید {0} با هش اولیه سبد خرید {1} مطابقت ندارد.");

        builder.AddOrUpdate(prefix + "NoMatchingCartTotal")
            .Value("Cannot recover order. The current cart total {0} does not match the paid amount {1}.")
            .Value("fa", "بازیابی سفارش ممکن نیست. مبلغ کل فعلی سبد خرید {0} با مبلغ پرداخت‌شده {1} مطابقت ندارد.");

        builder.AddOrUpdate(prefix + "EnableOrderRecovery")
            .Value("Recover missing orders")
            .Value("fa", "بازیابی سفارش‌های ثبت‌نشده")
            .Hint("Specifies whether a missing order should be recovered when a webhook notification about a successful payment is received.")
            .Hint("fa", "مشخص می‌کند در صورت دریافت اعلان وب‌هوک پرداخت موفق، سفارش ثبت‌نشده بازیابی شود یا خیر.");

        builder.AddOrUpdate(prefix + "OrderRecoveryMinAgeSeconds")
            .Value("Recover missing order x seconds after payment")
            .Value("fa", "بازیابی سفارش ثبت‌نشده پس از تعداد مشخصی ثانیه از پرداخت")
            .Hint("Specifies how many seconds must elapse after payment before a missing order is recovered. The value should not be too small, so that the order process has enough time to be completed. The default is 10 seconds.")
            .Hint("fa", "مشخص می‌کند چند ثانیه پس از پرداخت باید بگذرد تا سفارش ثبت‌نشده بازیابی شود. این مقدار نباید بیش از حد کم باشد تا فرایند سفارش فرصت کافی برای تکمیل داشته باشد. مقدار پیش‌فرض ۱۰ ثانیه است.");

        builder.AddOrUpdate(prefix + "OrderRecoveryMaxAgeHours")
            .Value("Recover missing orders only up to x hours after payment")
            .Value("fa", "بازیابی سفارش ثبت‌نشده فقط تا تعداد مشخصی ساعت پس از پرداخت")
            .Hint("Specifies how many hours after a payment is completed a missing order may be automatically recovered. If the payment is older than the specified value, automatic recovery will no longer be performed. 0 means unlimited age. The default is 24 hours.")
            .Hint("fa", "مشخص می‌کند تا چند ساعت پس از تکمیل پرداخت، سفارش ثبت‌نشده به‌صورت خودکار بازیابی شود. اگر از پرداخت بیش از مقدار مشخص‌شده گذشته باشد، بازیابی خودکار انجام نمی‌شود. مقدار ۰ به معنی بدون محدودیت است. مقدار پیش‌فرض ۲۴ ساعت است.");

        builder.AddOrUpdate("Admin.Rules.FilterDescriptor.DiscountApplied")
            .Value("Discount code applied")
            .Value("fa", "کد تخفیف اعمال شده است");
        builder.AddOrUpdate("Admin.Rules.FilterDescriptor.GiftCardApplied")
            .Value("Gift card applied")
            .Value("fa", "کارت هدیه اعمال شده است");
    }

    private static void MigrateCommonResources(LocaleResourcesBuilder builder)
    {
        builder.AddOrUpdate("Common.DatePicker.Today")
            .Value("Go to today")
            .Value("fa", "رفتن به امروز");
        builder.AddOrUpdate("Common.DatePicker.Clear")
            .Value("Clear selection")
            .Value("fa", "پاک کردن انتخاب");
        builder.AddOrUpdate("Common.DatePicker.Close")
            .Value("Close the picker")
            .Value("fa", "بستن انتخاب‌گر");
        builder.AddOrUpdate("Common.DatePicker.SelectMonth")
            .Value("Select Month")
            .Value("fa", "انتخاب ماه");
        builder.AddOrUpdate("Common.DatePicker.PrevMonth")
            .Value("Previous Month")
            .Value("fa", "ماه قبل");
        builder.AddOrUpdate("Common.DatePicker.NextMonth")
            .Value("Next Month")
            .Value("fa", "ماه بعد");
        builder.AddOrUpdate("Common.DatePicker.SelectYear")
            .Value("Select Year")
            .Value("fa", "انتخاب سال");
        builder.AddOrUpdate("Common.DatePicker.PrevYear")
            .Value("Previous Year")
            .Value("fa", "سال قبل");
        builder.AddOrUpdate("Common.DatePicker.NextYear")
            .Value("Next Year")
            .Value("fa", "سال بعد");
        builder.AddOrUpdate("Common.DatePicker.SelectDecade")
            .Value("Select Decade")
            .Value("fa", "انتخاب دهه");
        builder.AddOrUpdate("Common.DatePicker.PrevDecade")
            .Value("Previous Decade")
            .Value("fa", "دهه قبل");
        builder.AddOrUpdate("Common.DatePicker.NextDecade")
            .Value("Next Decade")
            .Value("fa", "دهه بعد");
        builder.AddOrUpdate("Common.DatePicker.PrevCentury")
            .Value("Previous Century")
            .Value("fa", "قرن قبل");
        builder.AddOrUpdate("Common.DatePicker.NextCentury")
            .Value("Next Century")
            .Value("fa", "قرن بعد");
        builder.AddOrUpdate("Common.DatePicker.PickHour")
            .Value("Pick Hour")
            .Value("fa", "انتخاب ساعت");
        builder.AddOrUpdate("Common.DatePicker.IncrementHour")
            .Value("Increment Hour")
            .Value("fa", "افزایش ساعت");
        builder.AddOrUpdate("Common.DatePicker.DecrementHour")
            .Value("Decrement Hour")
            .Value("fa", "کاهش ساعت");
        builder.AddOrUpdate("Common.DatePicker.PickMinute")
            .Value("Pick Minute")
            .Value("fa", "انتخاب دقیقه");
        builder.AddOrUpdate("Common.DatePicker.IncrementMinute")
            .Value("Increment Minute")
            .Value("fa", "افزایش دقیقه");
        builder.AddOrUpdate("Common.DatePicker.DecrementMinute")
            .Value("Decrement Minute")
            .Value("fa", "کاهش دقیقه");
        builder.AddOrUpdate("Common.DatePicker.PickSecond")
            .Value("Pick Second")
            .Value("fa", "انتخاب ثانیه");
        builder.AddOrUpdate("Common.DatePicker.IncrementSecond")
            .Value("Increment Second")
            .Value("fa", "افزایش ثانیه");
        builder.AddOrUpdate("Common.DatePicker.DecrementSecond")
            .Value("Decrement Second")
            .Value("fa", "کاهش ثانیه");
        builder.AddOrUpdate("Common.DatePicker.TogglePeriod")
            .Value("Toggle Period")
            .Value("fa", "تغییر قبل یا بعد از ظهر");
        builder.AddOrUpdate("Common.DatePicker.SelectTime")
            .Value("Select Time")
            .Value("fa", "انتخاب زمان");
        builder.AddOrUpdate("Common.DatePicker.SelectDate")
            .Value("Select Date")
            .Value("fa", "انتخاب تاریخ");

        builder.AddOrUpdate("Admin.Header.Account")
            .Value("Account")
            .Value("fa", "حساب کاربری");
        builder.AddOrUpdate("Admin.Header.ExpandNavigation")
            .Value("Expand navigation")
            .Value("fa", "باز کردن منوی ناوبری");
        builder.AddOrUpdate("Admin.Header.CollapseNavigation")
            .Value("Collapse navigation")
            .Value("fa", "جمع کردن منوی ناوبری");
        builder.AddOrUpdate("Admin.Header.ExpandNavigation.Short")
            .Value("Expand")
            .Value("fa", "باز کردن");
        builder.AddOrUpdate("Admin.Header.CollapseNavigation.Short")
            .Value("Collapse")
            .Value("fa", "جمع کردن");

        builder.AddOrUpdate("Common.Email")
            .Value("Email")
            .Value("fa", "ایمیل");

        builder.AddOrUpdate("Admin.Common.Store.LimitedTo")
            .Value("Limited to stores")
            .Value("fa", "محدود به فروشگاه‌ها")
            .Hint("Specifies whether the object is only available in certain stores.")
            .Hint("fa", "مشخص می‌کند این مورد فقط در فروشگاه‌های مشخصی در دسترس باشد یا خیر.");

        builder.AddOrUpdate("BonakMarket.AI.Prompts.UseImagePlaceholders")
            .Value("If an image is to be inserted, output this HTML placeholder: <div class=\"mb-3\"><sm-icon name=\"file-image\" size=\"xl\" class=\"ai-preview-file\" title=\"SECTION_HEADING\"></sm-icon></div>. Replace SECTION_HEADING with the associated section heading, escaped for an HTML attribute. Keep the element names and all other attributes exactly as shown. The sm-icon element must remain empty and have an explicit closing tag; do not replace it with an i, img or svg element or add Font Awesome classes.")
            .Value("fa", "در صورت نیاز به درج تصویر، این جای‌نگهدار HTML را تولید کنید: <div class=\"mb-3\"><sm-icon name=\"file-image\" size=\"xl\" class=\"ai-preview-file\" title=\"SECTION_HEADING\"></sm-icon></div>. مقدار SECTION_HEADING را با عنوان بخش مربوطه جایگزین کنید و آن را برای استفاده در صفت HTML به‌درستی escape کنید. نام عناصر و تمام صفات دیگر را دقیقاً مطابق نمونه نگه دارید. عنصر sm-icon باید خالی بماند و تگ بسته‌شونده صریح داشته باشد؛ آن را با عنصر i، img یا svg جایگزین نکنید و کلاس‌های Font Awesome را اضافه نکنید.");

        builder.AddOrUpdate("Common.Select.AddPlaceholder")
            .Value("＋ Add…")
            .Value("fa", "＋ افزودن…");

        builder.AddOrUpdate("Common.MoreOptions")
            .Value("More options")
            .Value("fa", "گزینه‌های بیشتر");

        builder.AddOrUpdate("Admin.DataExchange.Export.Filter.IsPublished.Hint")
            .Value("Specifies whether only published objects are exported, provided the object has a publishing setting.")
            .Value("fa", "مشخص می‌کند فقط موارد منتشرشده در خروجی قرار گیرند، به شرطی که مورد دارای تنظیم انتشار باشد.");

        builder.AddOrUpdate("Footer.Info")
            .Value("Information")
            .Value("fa", "اطلاعات");

        builder.AddOrUpdate("BonakMarket.AI.Prompts.DontUseHtml")
            .Value("Return plain text only. Do not use HTML tags.")
            .Value("fa", "فقط متن ساده برگردانید. از تگ‌های HTML استفاده نکنید.");

        builder.AddOrUpdate("Admin.Common.AddEntry")
            .Value("Add entry…")
            .Value("fa", "افزودن مورد…");
        builder.AddOrUpdate("Admin.Common.Reorder")
            .Value("Reorder (Up/Down arrow keys)")
            .Value("fa", "تغییر ترتیب (کلیدهای جهت بالا/پایین)");

        builder.AddOrUpdate("Admin.Common.InvalidFileName")
            .Value("Invalid file name \"{0}\".")
            .Value("fa", "نام فایل «{0}» نامعتبر است.");
    }
}
