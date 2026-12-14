using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Messaging;
using BonakMarket.Data.Caching;
using BonakMarket.Engine;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Maps the native stock channel selection to the private storefront contract.</summary>
public sealed class StockNotificationChannelFacade(SmartDbContext db, StorefrontRequestContext request,
    IStockSubscriptionService subscriptions, ISettingFactory settings, IApplicationContext app,
    Lazy<IEnumerable<IStorefrontSmsProfileService>> profiles)
{
    internal static bool TryChannel(string code, out StockNotificationChannel channel)
    {
        channel = code switch
        {
            "email" => StockNotificationChannel.Email,
            "in_app" => StockNotificationChannel.InApp,
            "sms" => StockNotificationChannel.Sms,
            _ => default
        };
        return channel != default;
    }

    /// <summary>Reads the current request and choices without creating a subscription.</summary>
    public async Task<(StockChannelSelectionStatus Status, StockNotificationChannelStateDto State)> GetAsync(
        int productId, CancellationToken ct)
    {
        var customer = request.Customer;
        int store = request.StoreId;
        var visible = StockNotificationEligibility.VisibleProducts(db, customer.Id, store, DateTime.UtcNow)
            .AsNoTracking().AsNoCaching();
        if (!await StockNotificationEligibility.EligibleCustomers(db).AsNoTracking().AsNoCaching()
                .AnyAsync(x => x.Id == customer.Id, ct) ||
            !await db.Stores.AsNoTracking().AsNoCaching().AnyAsync(x => x.Id == store, ct) ||
            !await visible.AnyAsync(x => x.Id == productId, ct))
        {
            return (StockChannelSelectionStatus.NotFound, null);
        }

        var rows = await StorefrontScope.StockSubscriptions(db, customer, store).AsNoTracking().AsNoCaching()
            .Where(x => x.ProductId == productId).Take(2).ToListAsync(ct);
        if (rows.Count > 1 || rows.Any(x => !Enum.IsDefined(x.Channel)))
        {
            return (StockChannelSelectionStatus.Conflict, null);
        }

        var choices = new List<string>();
        if (db.Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer" &&
            await StockNotificationEligibility.SubscribableProducts(visible)
                .AnyAsync(x => x.Id == productId && x.StockQuantity <= 0, ct))
        {
            if (!string.IsNullOrWhiteSpace(customer.Email) && customer.Email.IsEmail() &&
                !customer.Email.EndsWith("@accounts.invalid", StringComparison.OrdinalIgnoreCase))
            {
                choices.Add("email");
            }

            var global = await settings.LoadSettingsAsync<CustomerNotificationSettings>(0);
            var policy = await settings.LoadSettingsAsync<CustomerNotificationSettings>(store);
            if (ModuleAvailable(StockNotificationChannel.InApp) &&
                StockNotificationPolicy.Allows(global, policy, StockNotificationChannel.InApp))
            {
                choices.Add("in_app");
            }

            if (ModuleAvailable(StockNotificationChannel.Sms) &&
                StockNotificationPolicy.Allows(global, policy, StockNotificationChannel.Sms))
            {
                var profile = profiles.Value.SingleOrDefault();
                if (profile != null && SmsPhoneNormalizer.Normalize(await profile.GetVerifiedPhoneAsync(customer.Id, ct)) != null)
                {
                    choices.Add("sms");
                }
            }
        }

        var current = rows.SingleOrDefault();
        return (StockChannelSelectionStatus.Success, new(productId, current == null ? null : Map(current), choices));
    }

    /// <summary>Creates or replaces the channel using native subscription validation and persistence.</summary>
    public async Task<(StockChannelSelectionStatus Status, StockSubscriptionChannelDto Subscription)> SetAsync(
        int productId, StockNotificationChannel channel, CancellationToken ct)
    {
        if (!ModuleAvailable(channel))
        {
            return (StockChannelSelectionStatus.Unavailable, null);
        }

        var (status, subscription) = await subscriptions.SetChannelAsync(productId, request.Customer,
            request.StoreId, channel, ct);
        return (status, subscription == null ? null : Map(subscription));
    }

    private bool ModuleAvailable(StockNotificationChannel channel) => channel == StockNotificationChannel.Email ||
        (app.IsInstalled && app.ModuleCatalog.HasModule("BonakMarket.Messaging") &&
         (channel != StockNotificationChannel.Sms ||
          (app.ModuleCatalog.HasModule("BonakMarket.MultiSms") && app.ModuleCatalog.HasModule("BonakMarket.Identity"))));

    private static StockSubscriptionChannelDto Map(BackInStockSubscription subscription) =>
        new(subscription.Id, subscription.ProductId, subscription.Channel switch
        {
            StockNotificationChannel.Email => "email",
            StockNotificationChannel.InApp => "in_app",
            StockNotificationChannel.Sms => "sms",
            _ => throw new InvalidOperationException("Unknown stock subscription channel.")
        }, subscription.CreatedOnUtc, subscription.QueuedOnUtc.HasValue);
}
