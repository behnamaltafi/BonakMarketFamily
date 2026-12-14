using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Messaging;
using BonakMarket.Data.Caching;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;
using BonakMarket.Messaging.Monitoring;

namespace BonakMarket.Messaging.Services;

internal sealed class StockSmsTransport(SmartDbContext db, ISettingFactory settings,
    Lazy<IEnumerable<ISmsSender>> senders, Lazy<IEnumerable<IStorefrontSmsProfileService>> profiles,
    SmsDispatchFence fence) : IMessageTransport
{
    public ILogger Logger { get; set; } = NullLogger.Instance;

    /// <inheritdoc/>
    public string Destination => MessageDestinations.StockSms;

    /// <inheritdoc/>
    public async Task<bool> DispatchAsync(int id, Guid owner, CancellationToken ct)
    {
        DeliveryScope.EnsureClean(db);
        var row = await db.Set<OutboxMessage>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id &&
            x.Destination == Destination && x.RedactedOnUtc == null && x.Status == OutboxStatus.Processing &&
            x.LockId == owner && x.LockedUntilUtc > DateTime.UtcNow, ct);
        if (row == null)
        {
            return false;
        }

        var intent = StockSmsIntent.Read(row) ?? throw new PermanentMessageException();
        if (DateTime.UtcNow - intent.QueuedOnUtc > OrderSmsTransport.MaximumAge)
        {
            return await SuppressAsync(intent, id, owner, "sms_expired", true, ct);
        }

        var global = await settings.LoadSettingsAsync<CustomerNotificationSettings>(0);
        var store = await settings.LoadSettingsAsync<CustomerNotificationSettings>(intent.StoreId);
        if (!StockNotificationPolicy.Allows(global, store, StockNotificationChannel.Sms))
        {
            return await SuppressAsync(intent, id, owner, "sms_not_eligible", true, ct);
        }

        var available = intent.Match(StockNotificationEligibility.AvailableSubscriptions(db, DateTime.UtcNow));
        if (!await available.AsNoTracking().AsNoCaching().AnyAsync(ct))
        {
            return await SuppressAsync(intent, id, owner, "sms_not_eligible", true, ct);
        }

        var sender = senders.Value.SingleOrDefault();
        var profile = profiles.Value.SingleOrDefault();
        if (sender == null || profile == null)
        {
            return await SuppressAsync(intent, id, owner, "sms_channel_unavailable", false, ct);
        }

        string phone = SmsPhoneNormalizer.Normalize(await profile.GetVerifiedPhoneAsync(intent.CustomerId, ct));
        if (phone == null)
        {
            return await SuppressAsync(intent, id, owner, "sms_no_verified_phone", false, ct);
        }

        string name = await db.Products.AsNoTracking().AsNoCaching().Where(x => x.Id == intent.ProductId)
            .Select(x => x.Name).SingleOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(name) || name.Length > 500 || name.Any(char.IsControl))
        {
            return await SuppressAsync(intent, id, owner, "sms_invalid_product_name", false, ct);
        }

        // Refresh administrator policy immediately before the durable fence.
        global = await settings.LoadSettingsAsync<CustomerNotificationSettings>(0);
        store = await settings.LoadSettingsAsync<CustomerNotificationSettings>(intent.StoreId);
        if (!StockNotificationPolicy.Allows(global, store, StockNotificationChannel.Sms))
        {
            return await SuppressAsync(intent, id, owner, "sms_not_eligible", true, ct);
        }

        var request = new SmsSendRequest(phone, null)
        {
            DeliveryMode = SmsDeliveryMode.Template,
            TemplateKey = StockSmsIntent.TemplateKey,
            TemplateParameters = new Dictionary<string, string>
            {
                ["ProductName"] = name,
                ["ProductId"] = intent.ProductId.ToString(System.Globalization.CultureInfo.InvariantCulture)
            }
        };

        // Consume the exact selection in the same commit as the no-retry
        // fence. A cancellation or replacement that wins the race prevents SMS.
        if (!await fence.BeginAsync(id, owner, ct, Destination, async token =>
        {
            var current = intent.Match(StockNotificationEligibility.AvailableSubscriptions(db, DateTime.UtcNow));
            return await intent.Match(db).Where(x => current.Any(s => s.Id == x.Id))
                .ExecuteDeleteAsync(token) == 1;
        }))
        {
            return await SuppressAsync(intent, id, owner, "sms_not_eligible", true, ct);
        }

        return await SmsTransportDelivery.SendAsync(sender, request, fence, id, owner, Destination, Logger, ct);
    }

    private async Task<bool> SuppressAsync(StockSmsIntent intent, int id, Guid owner, string code,
        bool waitForStock, CancellationToken ct)
    {
        bool changed = await fence.SuppressAsync(id, owner, code, ct, Destination, async token =>
        {
            if (waitForStock)
            {
                await intent.Match(db).ExecuteUpdateAsync(s => s.SetProperty(x => x.QueuedOnUtc, (DateTime?)null), token);
            }
            else
            {
                await intent.Match(db).ExecuteDeleteAsync(token);
            }
        });
        if (changed)
        {
            MessagingMetrics.SmsOutcome(Destination, "suppressed");
        }

        return changed;
    }
}
