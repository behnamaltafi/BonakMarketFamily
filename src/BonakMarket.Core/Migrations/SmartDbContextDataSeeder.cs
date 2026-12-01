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
        builder.AddOrUpdate("Admin.Configuration.Languages.GermanNotSupported")
            .Value("German is no longer a supported application language.")
            .Value("fa", "زبان آلمانی دیگر در این سامانه پشتیبانی نمی‌شود.");

        builder.AddOrUpdate("Admin.Configuration.Countries.Cities")
            .Value("Cities")
            .Value("fa", "شهرها");
        builder.AddOrUpdate("Admin.Configuration.Countries.Cities.Name").Value("City name").Value("fa", "نام شهر");
        builder.AddOrUpdate("Admin.Configuration.Countries.Cities.Invalid").Value("Enter a unique city name and a valid display order.").Value("fa", "نام یکتای شهر و ترتیب نمایش معتبر را وارد کنید.");
        builder.AddOrUpdate("Admin.Configuration.Countries.Cities.InUse").Value("The city is in use. Unpublish it instead.").Value("fa", "این شهر در حال استفاده است. به‌جای حذف، آن را از حالت انتشار خارج کنید.");
        builder.AddOrUpdate("Admin.Configuration.Countries.Cities.ProvinceInUse").Value("The province is associated with cities or addresses.").Value("fa", "این استان به شهرها یا نشانی‌ها مرتبط است.");
        builder.AddOrUpdate("Admin.Address.Coordinates").Value("Coordinates").Value("fa", "مختصات جغرافیایی");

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
        builder.AddOrUpdate("Admin.Configuration.Settings.StoreScope.OwnValues",
            "Break inheritance",
            "Vererbung aufheben",
            "Use separate values for all settings on this page in this store.",
            "Alle Einstellungen dieser Seite für diesen Shop separat festlegen.");

        string prefix = "Admin.Configuration.Settings.Catalog.";

        builder.AddOrUpdate(prefix + "ShowManufacturersOnHomepage", "Show manufacturers on the homepage", "Hersteller auf der Startseite anzeigen");
        builder.AddOrUpdate(prefix + "ManufacturerItemsToDisplayOnHomepage",
            "Maximum number of manufacturers on the homepage",
            "Maximale Herstelleranzahl auf der Startseite",
            "Specifies the maximum number of manufacturers displayed on the homepage.",
            "Legt fest, wie viele Hersteller höchstens auf der Startseite angezeigt werden.");
        builder.AddOrUpdate(prefix + "ShowManufacturersInOffCanvas",
            "Show manufacturers in the OffCanvas menu",
            "Hersteller im OffCanvas-Menü anzeigen",
            "Specifies whether manufacturers are displayed in the OffCanvas menu. This is the navigation menu that slides in from the side and that customers open using the menu button on mobile devices.",
            "Legt fest, ob Hersteller im OffCanvas-Menü angezeigt werden. Das ist das seitlich eingeblendete Navigationsmenü, das Kunden über die Menü-Schaltfläche auf mobilen Endgeräten öffnen.");
        builder.AddOrUpdate(prefix + "ManufacturerItemsToDisplayInOffcanvasMenu",
            "Maximum number of manufacturers in the OffCanvas menu",
            "Maximale Herstelleranzahl im OffCanvas-Menü",
            "Specifies the maximum number of manufacturers displayed in the OffCanvas menu.",
            "Legt fest, wie viele Hersteller höchstens im OffCanvas-Menü angezeigt werden.");
        builder.AddOrUpdate(prefix + "ShowManufacturerPictures.Hint",
            "Specifies whether manufacturer images are displayed in manufacturer lists on the homepage and in the OffCanvas menu.",
            "Legt fest, ob Herstellerbilder in den Herstellerlisten auf der Startseite und im OffCanvas-Menü angezeigt werden.");
        builder.AddOrUpdate(prefix + "HideManufacturerDefaultPictures", "Hide manufacturer placeholder images", "Hersteller-Platzhalterbilder ausblenden");
        builder.AddOrUpdate(prefix + "SortManufacturersAlphabetically", "Sort manufacturer overview alphabetically", "Herstellerübersicht alphabetisch sortieren");

        builder.AddOrUpdate(prefix + "AllowDifferingEmailAddressForEmailAFriend",
            "Allow a different email address",
            "Abweichende E-Mail-Adresse erlauben",
            "Specifies whether customers can change their own email address in the product recommendation form. Otherwise, the address from their customer account is used and cannot be edited. Enable this option also if guests are allowed to recommend products by email.",
            "Legt fest, ob Kunden ihre eigene E-Mail-Adresse im Weiterempfehlungsformular ändern dürfen. Andernfalls wird die Adresse aus dem Kundenkonto verwendet und kann nicht bearbeitet werden. Aktivieren Sie diese Option auch, wenn Gäste Produkte per E-Mail weiterempfehlen dürfen.");

        builder.AddOrUpdate(prefix + "NotifyStoreOwnerAboutNewProductReviews",
            "Notify about new reviews by email",
            "Über neue Bewertungen per E-Mail informieren",
            "Specifies whether the store owner is notified by email when a new product review is submitted.",
            "Legt fest, ob der Shop-Betreiber bei einer neuen Produktbewertung per E-Mail benachrichtigt wird.");

        builder.AddOrUpdate(prefix + "ReviewsDisplay", "Show reviews…", "Bewertungen anzeigen…");
        builder.AddOrUpdate(prefix + "ShowProductReviewsInProductLists", "In product lists", "In Produktlisten");
        builder.AddOrUpdate(prefix + "ShowProductReviewsInProductDetail", "On the product detail page", "Auf der Produktdetailseite");

        builder.AddOrUpdate(prefix + "ProductReviewsGroup", "Product reviews", "Produktbewertungen");
        builder.AddOrUpdate(prefix + "ProductContactGroup", "Product inquiries & recommendations", "Produktanfragen & Weiterempfehlungen");
        builder.AddOrUpdate(prefix + "EmailAFriendEnabled",
            "Enable product recommendations by email",
            "Weiterempfehlung per E-Mail aktivieren",
            "Specifies whether customers can recommend a product by email.",
            "Legt fest, ob Kunden ein Produkt per E-Mail weiterempfehlen können.");

        prefix = "Admin.Configuration.Settings.Price.";

        builder.AddOrUpdate(prefix + "ShowOfferCountdownRemainingHours",
            "Show countdown before offer ends",
            "Countdown vor Angebotsende anzeigen",
            "Specifies how many hours before an offer ends a countdown is displayed on the product detail page and in the shopping cart. A value of 72 hours displays it during the last three days. Only applies to offers with an end date. Leave the field empty to disable the countdown. A setting on the discount takes precedence.",
            "Legt fest, wie viele Stunden vor Angebotsende ein Countdown auf der Produktdetailseite und im Warenkorb angezeigt wird. Bei 72 Stunden erscheint er während der letzten drei Tage. Gilt nur für Angebote mit Enddatum. Lassen Sie das Feld leer, um den Countdown zu deaktivieren. Eine eigene Einstellung am Rabatt hat Vorrang.");

        builder.AddOrUpdate(prefix + "ApplyTierPricePercentageToAttributePriceAdjustments",
            "Apply tier discount to variant surcharges and reductions",
            "Staffelrabatt auf Variantenauf- und -abschläge anwenden",
            "Specifies whether percentage tier discounts also apply to price surcharges and reductions for variant options. For example, a 10% tier discount reduces a variant surcharge from €5.00 to €4.50. Applies to order quantities greater than 1 and not to variant options linked to products.",
            "Legt fest, ob prozentuale Staffelermäßigungen auch auf Preisaufschläge und Preisabschläge von Variantenoptionen angewendet werden. Beispielsweise reduziert eine Staffelermäßigung von 10 % einen Variantenaufschlag von 5,00 € auf 4,50 €. Gilt für Bestellmengen größer als 1 und nicht für Variantenoptionen mit Produktverknüpfung.");

        builder.AddOrUpdate(prefix + "CheckListPrices", "Check when displaying list prices…", "Bei Listenpreisen prüfen…");
        builder.AddOrUpdate(prefix + "ValidateDiscountLimitationsInLists", "Discount usage limits", "Rabatt-Nutzungsgrenzen");
        builder.AddOrUpdate(prefix + "ValidateDiscountRulesInLists", "Cart rules for discounts", "Warenkorbregeln von Rabatten");
        builder.AddOrUpdate(prefix + "ValidateDiscountGiftCardsInLists",
            "Gift cards in the cart",
            "Geschenkgutscheine im Warenkorb",
            "Checks for gift card products in the cart. The current implementation only rejects discounts on the order total or subtotal when gift cards are present. Regular product list price calculation processes product, category and manufacturer discounts, so this check currently has no effect there. This does not refer to redeemed coupon codes.",
            "Prüft auf Geschenkgutschein-Produkte im Warenkorb. Der vorhandene Code schließt dabei nur Rabatte auf die Bestell- oder Zwischensumme aus. Da die normale Produktlistenberechnung Produkt-, Warengruppen- und Markenrabatte verarbeitet, hat diese Prüfung dort derzeit keine Wirkung. Gemeint sind keine eingelösten Rabattcodes.");

        builder.AddOrUpdate(prefix + "IgnoreDiscounts",
            "Disable discounts",
            "Rabatte deaktivieren",
            "Specifies whether configured discounts are disregarded during price calculation. Special prices, tier prices and discounts on bundle items are not affected.",
            "Legt fest, ob eingerichtete Rabatte bei der Preisberechnung unberücksichtigt bleiben. Aktionspreise, Staffelpreise und Rabatte auf Bundle-Bestandteile sind davon nicht betroffen.");

        builder.AddOrUpdate(prefix + "ShowLoginForPriceNote.Hint",
            "Specifies whether the product detail page displays the message 'Prices are displayed after login.' when the visitor is not allowed to see prices. To display prices only to logged-in customers, revoke the price display permission for the 'Guests' customer group under 'Access control' and grant it to registered customers.",
            "Legt fest, ob auf der Produktdetailseite der Hinweis „Preise werden nach Anmeldung angezeigt.“ erscheint, wenn der Besucher keine Preise sehen darf. Um Preise nur angemeldeten Kunden anzuzeigen, entziehen Sie der Kundengruppe „Gäste“ unter „Zugriffsrechte“ das Recht zur Preisanzeige und erlauben es für registrierte Kunden.");

        builder.AddOrUpdate(prefix + "ShowVariantCombinationPriceAdjustment",
            "Show surcharges and reductions for variants",
            "Auf- und Abschläge bei Varianten anzeigen",
            "Specifies whether price surcharges and reductions are displayed for variant options, for example 'Extra large (+ €5.00)'. This setting only affects the display; surcharges and reductions are still included in the product price.",
            "Legt fest, ob Preisaufschläge und Preisabschläge bei Variantenoptionen angezeigt werden, beispielsweise „Extra groß (+ 5,00 €)“. Die Einstellung betrifft nur die Anzeige; die Auf- und Abschläge werden weiterhin im Produktpreis berücksichtigt.");

        prefix = "Admin.Configuration.Settings.Catalog.";

        builder.AddOrUpdate(prefix + "ProductsAlsoPurchasedEnabled",
            "Enable 'Also purchased'",
            "„Auch gekauft“ aktivieren",
            "Specifies whether products ordered together with this product are displayed on the product detail page.",
            "Legt fest, ob auf der Produktdetailseite Produkte angezeigt werden, die zusammen mit diesem Produkt bestellt wurden.");
        builder.AddOrUpdate(prefix + "ProductsAlsoPurchasedNumber",
            "Maximum number of products",
            "Maximale Produktanzahl",
            "Specifies the maximum number of products displayed in the 'Also purchased' section.",
            "Legt fest, wie viele Produkte im Bereich „Auch gekauft“ höchstens angezeigt werden.");
        builder.AddOrUpdate(prefix + "RecentlyViewedProductsEnabled",
            "Enable 'Recently viewed'",
            "„Zuletzt angesehen“ aktivieren",
            "Specifies whether customers can see their recently viewed products on a dedicated overview page and in additional product overviews throughout the store.",
            "Legt fest, ob Kunden ihre zuletzt angesehenen Produkte auf einer eigenen Übersichtsseite und in ergänzenden Produktübersichten im Shop sehen können.");
        builder.AddOrUpdate(prefix + "RecentlyViewedProductsNumber",
            "Maximum number of products",
            "Maximale Produktanzahl",
            "Specifies the maximum number of products displayed in the 'Recently viewed' section.",
            "Legt fest, wie viele Produkte im Bereich „Zuletzt angesehen“ höchstens angezeigt werden.");
        builder.AddOrUpdate(prefix + "RecentlyAddedProductsEnabled",
            "Enable 'New arrivals'",
            "„Neu eingetroffen“ aktivieren",
            "Specifies whether customers can view the most recently added products on the 'New arrivals' page.",
            "Legt fest, ob Kunden die zuletzt hinzugefügten Produkte auf der Seite „Neu eingetroffen“ ansehen können.");
        builder.AddOrUpdate(prefix + "RecentlyAddedProductsNumber",
            "Maximum number of products",
            "Maximale Produktanzahl",
            "Specifies the maximum number of products displayed in the 'New arrivals' section.",
            "Legt fest, wie viele Produkte im Bereich „Neu eingetroffen“ höchstens angezeigt werden.");

        builder.AddOrUpdate(prefix + "ShowLinkedAttributeValueQuantity",
            "Show product quantity in variant selection",
            "Produktmenge in der Variantenauswahl anzeigen",
            "Specifies whether variant options linked to a product display the configured quantity before the name, for example '2 x spare battery'. The quantity is only displayed when it is greater than 1 and the customer is allowed to see prices.",
            "Legt fest, ob bei Variantenoptionen mit Produktverknüpfung die hinterlegte Stückzahl vor dem Namen angezeigt wird, beispielsweise „2 x Ersatzakku“. Die Angabe erscheint nur bei Mengen größer als 1 und wenn der Kunde Preise sehen darf.");
        builder.AddOrUpdate(prefix + "ShowLinkedAttributeValueImage",
            "Show product image in variant selection",
            "Produktbild in der Variantenauswahl anzeigen",
            "Specifies whether variant options linked to a product use the linked product's first image as a thumbnail. The display depends on the variant attribute's control type.",
            "Legt fest, ob bei Variantenoptionen mit Produktverknüpfung das erste Bild des verknüpften Produkts als Vorschaubild verwendet wird. Die Darstellung hängt vom Auswahltyp des Variantenattributs ab.");

        builder.AddOrUpdate(prefix + "AdditionalProductOverviews", "Additional product overviews", "Weitere Produktübersichten");
        builder.AddOrUpdate(prefix + "ShowProductCondition", "Item condition", "Artikelzustand");
        builder.AddOrUpdate(prefix + "ShowProductTags", "Tags", "Tags");
        builder.AddOrUpdate(prefix + "ShowManufacturerInProductDetail", "Manufacturer/brand", "Hersteller/Marke");
        builder.AddOrUpdate(prefix + "ShowManufacturerPicturesInProductDetail", "Brand logo", "Markenlogo");

        builder.AddOrUpdate(prefix + "ShowShortDescriptionInGridStyleLists", "Short description", "Kurzbeschreibung");
        builder.AddOrUpdate(prefix + "ShowManufacturerInGridStyleLists", "Manufacturer/brand", "Hersteller/Marke");
        builder.AddOrUpdate(prefix + "ShowProductOptionsInLists", "Variant names", "Variantnamen");
        builder.AddOrUpdate(prefix + "ShowColorSquaresInLists", "Color variants", "Farbvarianten");
        builder.AddOrUpdate(prefix + "ShowManufacturerLogoInLists", "Brand logo instead of brand name", "Markenlogo statt Markenname");
        builder.AddOrUpdate(prefix + "LinkManufacturerLogoInLists", "Link brand logo", "Markenlogo verlinken");

        builder.AddOrUpdate(prefix + "IgnoreFeaturedProducts",
            "Hide featured products block",
            "Top-Produkte-Block ausblenden",
            "Disables the separate featured products block on category and manufacturer pages. Whether featured products appear in the regular product list is controlled by 'Show featured products in lists'.",
            "Deaktiviert den separaten Top-Produkte-Block auf Warengruppen- und Markenseiten. Ob Top-Produkte in der normalen Produktliste erscheinen, wird durch „Top-Produkte in Listen anzeigen“ festgelegt.");

        builder.AddOrUpdate(prefix + "IncludeInCompareProducts", "Include in product comparisons…", "Beim Produktvergleich einbeziehen…");
        builder.AddOrUpdate(prefix + "IncludeShortDescriptionInCompareProducts", "Short description", "Kurzbeschreibung");
        builder.AddOrUpdate(prefix + "IncludeFullDescriptionInCompareProducts", "Full description", "Komplette Beschreibung");

        builder.AddOrUpdate(prefix + "ShowProductInformation", "Show product information…", "Produktinformationen anzeigen…");
        builder.AddOrUpdate(prefix + "ShowProductSku",
            "SKU",
            "Artikelnummer",
            "Specifies whether SKUs are displayed on product detail pages, in the list view of product lists, in product comparisons, in the shopping cart, on the wishlist and during checkout. Also applies to order and shipment details and printed orders and packing slips.",
            "Legt fest, ob Artikelnummern auf Produktdetailseiten, in der Listenansicht von Produktlisten, im Produktvergleich, im Warenkorb, auf der Merkliste und im Bestellvorgang angezeigt werden. Die Einstellung gilt auch für Bestell- und Versanddetails sowie die Druckansicht von Bestellungen und Lieferscheinen.");
        builder.AddOrUpdate(prefix + "ShowManufacturerPartNumber",
            "Manufacturer part number",
            "Herstellerartikelnummer",
            "Check the box to show manufacturer part numbers in public store.",
            "Legt fest, ob die Hersteller-Produktnummer im Shop angezeigt werden soll.");
        builder.AddOrUpdate(prefix + "ShowGtin",
            "GTIN",
            "GTIN",
            "Check the box to show GTIN in public store.",
            "Legt fest, ob die EAN Nummer im Shop angezeigt werden soll.");
        builder.AddOrUpdate(prefix + "ShowWeight",
            "Weight",
            "Gewicht",
            "Specifies whether the product weight is displayed on the product detail page, in the list view of product lists and in product comparisons. Weight display in the shopping cart is configured separately in the shopping cart settings.",
            "Legt fest, ob das Produktgewicht auf der Produktdetailseite, in der Listenansicht von Produktlisten und im Produktvergleich angezeigt wird. Die Gewichtsanzeige im Warenkorb wird separat in den Warenkorb-Einstellungen festgelegt.");
        builder.AddOrUpdate(prefix + "ShowDimensions",
            "Dimensions",
            "Abmessungen",
            "Specifies whether width, height and length are displayed on the product detail page, in the list view of product lists and in product comparisons.",
            "Legt fest, ob Breite, Höhe und Länge auf der Produktdetailseite, in der Listenansicht von Produktlisten und im Produktvergleich angezeigt werden.");
        builder.AddOrUpdate(prefix + "ShowDefaultQuantityUnit",
            "Use default quantity unit",
            "Standard-Verpackungseinheit verwenden",
            "Specifies whether the default quantity unit is used when no quantity unit is assigned to the product.",
            "Legt fest, ob die Standard-Verpackungseinheit verwendet wird, wenn dem Produkt keine Verpackungseinheit zugewiesen ist.");
        builder.AddOrUpdate(prefix + "ShowDefaultDeliveryTime",
            "Use default delivery time",
            "Standard-Lieferzeit verwenden",
            "Specifies whether the default delivery time is used when no delivery time is assigned to the product.",
            "Legt fest, ob die Standard-Lieferzeit verwendet wird, wenn dem Produkt keine Lieferzeit zugewiesen ist.");

        builder.AddOrUpdate("Admin.CatalogSettings.ProductDisplay", "Shared product settings", "Übergreifende Produkteinstellungen");
        builder.AddOrUpdate("Admin.CatalogSettings.ProductDisplay.Info",
            "These settings are used in multiple places in the store. For example, the SKU display setting also controls its display on orders; the placeholder image setting applies to products and the shopping cart, among other places.",
            "Diese Einstellungen werden an mehreren Stellen im Shop verwendet. Beispielsweise steuert die Artikelnummer-Anzeige auch die Darstellung bei Bestellungen; die Einstellung für Platzhalterbilder wirkt unter anderem bei Produkten und im Warenkorb.");

        builder.AddOrUpdate(prefix + "DefaultProductListPageSize",
            "Products per page",
            "Produkte pro Seite",
            "Specifies how many products are displayed on a product list page.",
            "Legt fest, wie viele Produkte auf einer Produktlistenseite angezeigt werden.");

        builder.AddOrUpdate(prefix + "ProductTileContent", "Product tile content", "Inhalt der Produktkacheln");

        builder.AddOrUpdate(prefix + "AllowProductViewModeChanging.Hint",
            "Displays a switch between grid and list views in product lists for customers. The initial view is set with 'Default view mode'.",
            "Zeigt Kunden einen Umschalter zwischen Raster- und Listenansicht in Produktlisten an. Die anfängliche Darstellung legen Sie mit „Standardansicht“ fest.");

        builder.AddOrUpdate(prefix + "KeepOnSubPages",
            "Keep when paging and filtering…",
            "Beim Blättern und Filtern beibehalten…",
            "Specifies which content remains visible from page 2 of the product list onwards and when filters are active.",
            "Legt fest, welche Inhalte ab Seite 2 der Produktliste und bei aktiven Filtern weiterhin angezeigt werden.");
        builder.AddOrUpdate(prefix + "IncludeFeaturedProductsInSubPages", "Featured products", "Top-Produkte");
        builder.AddOrUpdate(prefix + "ShowSubCategoriesInSubPages",
            "Subcategories",
            "Unterwarengruppen",
            "Keeps subcategories visible from page 2 onwards and when filters are active. Only applies when subcategories are displayed above the product list.",
            "Zeigt Unterwarengruppen auch ab Seite 2 der Produktliste und bei aktiven Filtern an. Gilt nur für die Anzeige oberhalb der Produktliste.");
        builder.AddOrUpdate(prefix + "ShowDescriptionInSubPages",
            "Page descriptions",
            "Seitenbeschreibungen",
            "Keeps category and manufacturer descriptions visible from page 2 onwards and when filters are active.",
            "Zeigt Beschreibungen von Warengruppen und Marken auch ab Seite 2 der Produktliste und bei aktiven Filtern an.");

        builder.AddOrUpdate("Admin.Configuration.Settings.Order.ReturnRequestReasons",
            "Available return reasons",
            "Retourengründe",
            "Specify the reasons customers can select when submitting a return request. Add a separate entry for each reason.",
            "Legen Sie die Gründe fest, die Kunden bei einem Retourenantrag auswählen können. Fügen Sie für jeden Grund einen eigenen Eintrag hinzu.");

        builder.AddOrUpdate("Admin.Configuration.Settings.Order.ReturnRequestActions",
            "Available return actions",
            "Gewünschte Aktion für Retoure",
            "Specify the actions customers can select when submitting a return request. Add a separate entry for each action. These actions are not used for legal withdrawal.",
            "Legen Sie die Aktionen fest, die Kunden bei einem Retourenantrag auswählen können. Fügen Sie für jede Aktion einen eigenen Eintrag hinzu. Diese Aktionen werden nicht für den gesetzlichen Widerruf verwendet.");

        builder.AddOrUpdate(prefix + "DefaultPageSizeOptions",
            "Page size options",
            "Seitengrößen",
            "Specify the page sizes customers can select in product lists.",
            "Legt die auswählbaren Seitengrößen in Produktlisten fest.");

        builder.AddOrUpdate("Admin.Configuration.Settings.CustomerUser.Salutations",
            "Salutations",
            "Anreden",
            "Specify the entries available for salutation selection when entering an address.",
            "Bestimmen Sie hier die Einträge, die bei der Adresserfassung als Anrede ausgewählt werden können.");

        builder.AddOrUpdate("Admin.Configuration.Settings.CustomerUser.CustomerNameAllowedCharacters",
            "Additional username characters",
            "Zusätzliche Zeichen für Benutzernamen",
            "When this field contains a value, usernames may contain the default characters a-z, A-Z, 0-9, space, -, ., _, @ and +, as well as the characters entered here."
            + " Leave empty to allow all characters.",
            "Wenn dieses Feld einen Wert enthält, dürfen Benutzernamen die Standardzeichen a-z, A-Z, 0-9, Leerzeichen, -, ., _, @ und + sowie die hier eingegebenen Zeichen enthalten."
            + " Leer lassen, um alle Zeichen zu erlauben.");

        const string defaultCharsStr = "<code>a-z</code>, <code>A-Z</code>, <code>0-9</code>, <code>-</code>, <code>.</code>, <code>_</code>, <code>@</code>, <code>+</code>";
        const string additionalCharsStr = "<code id=\"username-additional-characters\"></code>";

        builder.AddOrUpdate("Admin.Configuration.Settings.CustomerUser.CustomerNameAllowedCharacters.AdminHint",
            $"Allowed default characters: {defaultCharsStr}, including spaces. Additionally allowed: {additionalCharsStr}.",
            $"Erlaubte Standardzeichen: {defaultCharsStr}, einschließlich Leerzeichen. Zusätzlich erlaubt: {additionalCharsStr}.");

        builder.AddOrUpdate("Admin.Configuration.Settings.CustomerUser.CustomerNameAllowedCharacters.AllCharactersHint",
            "All characters are allowed.",
            "Alle Zeichen sind erlaubt.");

        builder.AddOrUpdate("Common.Variants", "Variants", "Varianten");

        builder.AddOrUpdate(prefix + "DisplayAllImagesNumber",
            "Show all product images up to",
            "Alle Produktbilder anzeigen bis",
            "Specifies the total number of product images up to which all images are displayed. When there are more images, the gallery only shows images of the selected variant and images not assigned to any variant. The limit can be set individually for each product.",
            "Legt fest, bis zu welcher Gesamtzahl alle Produktbilder angezeigt werden. Bei mehr Bildern zeigt die Galerie nur Bilder der gewählten Variante und Bilder ohne Variantenzuordnung. Die Grenze kann für jedes Produkt individuell festgelegt werden.");

        prefix = "Admin.Configuration.Settings.Price.";

        builder.AddOrUpdate(prefix + "RulesCalculateIncludingTax",
            "Cart rules calculate amounts including tax",
            "Warenkorbregeln berechnen Beträge inklusive Steuer",
            "Specifies whether shopping cart rules calculate amounts as inclusive of or exclusive of tax. If not specified (default), the tax settings for the respective shopping cart or customer apply.",
            "Legt fest, ob Warenkorbregeln die Beträge inklusive oder exklusive Umsatzsteuer berechnen. Falls nicht festgelegt (Standard), gelten die Steuereinstellungen des jeweiligen Warenkorbs bzw. Kunden.");

        builder.AddOrUpdate("Admin.Configuration.Settings.Performance.MaxVariantPriceCalculations",
            "Maximum number of price calculations for color and image swatches",
            "Maximale Anzahl an Preisberechnungen bei Farb- und Bildmustern",
            "Maximum number of full price calculations for color and image swatches, provided that attribute combinations with fixed prices exist. If this limit is exceeded, the prices for swatches are hidden.",
            "Maximale Anzahl vollständiger Preisberechnungen bei Farb- und Bildmustern, sofern Attributkombinationen mit festen Preisen existieren. Bei Überschreitung dieser Grenze werden die Preise für Farb- und Bildmuster ausgeblendet.");

        builder.AddOrUpdate("Admin.Configuration.Settings.CustomerUser.CustomerFormFields.Description",
            "Manage form fields that are displayed during registration. In order to ensure the address transfer from the registration form, it is necessary that the following fields are activated and filled in by the customer:<ul class=\"mb-0\"><li>First name</li><li>Last name</li><li>Email</li><li>and all fields that are selected as required in the tab <b>Addresses</b></li></ul>",
            "Sie können Formularfelder verwalten, die während der Registrierung angezeigt werden. Um die Adressübergabe aus dem Registrierungsformular zu gewährleisten, müssen folgende Felder aktiviert und vom Kunden ausgefüllt sein:<ul class=\"mb-0\"><li>Vorname</li><li>Nachname</li><li>E-Mail</li><li>und alle Felder die im Tab <b>Adressen</b> als erforderlich ausgewählt sind</li></ul>");

        builder.AddOrUpdate("Admin.Configuration.Settings.Icons", "Icons", "Icons");

        prefix = "Admin.Configuration.Settings.Icons.";

        builder.AddOrUpdate(prefix + "Description",
            "Choose which menu areas display icons and set their size and optional fallback icon. In My Account, icons are always displayed and only their size can be changed.",
            "Legen Sie fest, in welchen Menübereichen Icons angezeigt werden, und bestimmen Sie Größe und optionales Ersatzicon. Im Bereich Mein Konto werden Icons immer angezeigt; dort lässt sich nur ihre Größe ändern.");

        prefix += "Fields.";

        builder.AddOrUpdate(prefix + "MainMenu",
            "Main menu",
            "Hauptmenü",
            "Icon defaults for the top navigation. A store override applies to all options in this menu area.",
            "Icon-Vorgaben für die obere Hauptnavigation. Eine Shop-Überschreibung gilt für alle Optionen dieses Menübereichs.");

        builder.AddOrUpdate(prefix + "MainMenuDropdown",
            "Main menu dropdowns",
            "Hauptmenü-Dropdowns",
            "Icon defaults for the standard main menu dropdowns. A store override applies to all options in this menu area.",
            "Icon-Vorgaben für die normalen Hauptmenü-Dropdowns. Eine Shop-Überschreibung gilt für alle Optionen dieses Menübereichs.");

        builder.AddOrUpdate(prefix + "OffCanvasMenu",
            "Off-canvas menu",
            "Offcanvas-Menü",
            "Icon defaults for the off-canvas menu and all its submenu levels. A store override applies to this entire menu area.",
            "Icon-Vorgaben für das Offcanvas-Menü und alle nachgeladenen Untermenüebenen. Eine Shop-Überschreibung gilt für diesen gesamten Menübereich.");

        builder.AddOrUpdate(prefix + "CategoryMenu",
            "Category menu",
            "Kategoriemenü",
            "Icon defaults for the category navigation in the sidebar. A store override applies to all options in this menu area.",
            "Icon-Vorgaben für die Kategorienavigation in der Seitenleiste. Eine Shop-Überschreibung gilt für alle Optionen dieses Menübereichs.");

        builder.AddOrUpdate(prefix + "MyAccountIconSize",
            "My Account icon size",
            "Icon-Größe für Mein Konto",
            "Sets the icon size in My Account. This menu always displays its own icons.",
            "Legt die Icon-Größe im Bereich Mein Konto fest. Dieses Menü zeigt seine eigenen Icons immer an.");

        builder.AddOrUpdate(prefix + "DisplayIcons",
            "Display icons",
            "Icons anzeigen",
            "Shows entry icons in this menu area. Navigation controls remain visible.",
            "Zeigt Eintragsicons in diesem Menübereich an. Navigationssymbole bleiben sichtbar.");

        builder.AddOrUpdate(prefix + "Size",
            "Icon size",
            "Icon-Größe",
            "Default size for menu icons: 16px, 20px or 24px. A size configured on an individual icon takes precedence.",
            "Standardgröße für Menüicons: 16px, 20px oder 24px. Eine individuell am Icon konfigurierte Größe hat Vorrang.");

        builder.AddOrUpdate(prefix + "FallbackIcon",
            "Fallback icon",
            "Ersatzicon",
            "Fills missing icons only in menu blocks that already contain at least one entry icon.",
            "Füllt fehlende Icons nur in Menüblöcken auf, die bereits mindestens ein Eintragsicon enthalten.");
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
            .Value("de", "Gesamt");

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
