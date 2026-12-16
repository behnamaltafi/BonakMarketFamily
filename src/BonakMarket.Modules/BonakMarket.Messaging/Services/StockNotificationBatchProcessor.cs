using System.Data;
using System.Diagnostics;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Messaging;
using BonakMarket.Data.Caching;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Configuration;
using BonakMarket.Messaging.Monitoring;

namespace BonakMarket.Messaging.Services;

// Native scheduler invokes a bounded pass over explicit subscriptions, not over
// the product catalog. An independent SQL transaction owns each disposition.
/// <summary>Processes eligible stock subscriptions in an independent bounded SQL Server unit of work.</summary>
public sealed class StockNotificationBatchProcessor(IDbContextFactory<SmartDbContext> factory, ISettingFactory settings)
{
    // Native tasks are non-per-machine; this bounded progress hint survives scoped processor instances.
    private static int _lastAttemptedId;

    public ILogger Logger { get; set; } = NullLogger.Instance;

    internal async Task<int> RunAsync(CancellationToken ct)
    {
        var global = await settings.LoadSettingsAsync<CustomerNotificationSettings>(0);
        bool inApp = StockNotificationPolicy.Allows(global, global, StockNotificationChannel.InApp);
        bool sms = StockNotificationPolicy.Allows(global, global, StockNotificationChannel.Sms);
        if (!inApp && !sms)
        {
            return 0;
        }

        var options = NotificationProcessingOptions.From(await settings.LoadSettingsAsync<MessagingSettings>(0));
        var started = Stopwatch.StartNew();
        var budget = TimeSpan.FromSeconds(options.PassSeconds);
        await using var db = await factory.CreateDbContextAsync(ct);
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer")
        {
            return 0;
        }

        DeliveryScope.EnsureClean(db);
        var storeIds = await db.Stores.AsNoTracking().AsNoCaching().Select(x => x.Id).ToArrayAsync(ct);
        var inAppStores = new List<int>();
        var smsStores = new List<int>();
        foreach (int id in storeIds)
        {
            ct.ThrowIfCancellationRequested();
            if (started.Elapsed >= budget)
                return 0;
            var store = await settings.LoadSettingsAsync<CustomerNotificationSettings>(id);
            if (inApp && StockNotificationPolicy.Allows(global, store, StockNotificationChannel.InApp))
            {
                inAppStores.Add(id);
            }

            if (sms && StockNotificationPolicy.Allows(global, store, StockNotificationChannel.Sms))
            {
                smsStores.Add(id);
            }
        }

        if (inAppStores.Count == 0 && smsStores.Count == 0)
        {
            return 0;
        }

        var eligible = StockNotificationEligibility.AvailableSubscriptions(db, DateTime.UtcNow)
            .AsNoTracking().AsNoCaching()
            .Where(x => x.QueuedOnUtc == null &&
                ((x.Channel == StockNotificationChannel.InApp && inAppStores.Contains(x.StoreId)) ||
                 (x.Channel == StockNotificationChannel.Sms && smsStores.Contains(x.StoreId))));
        var ids = await SelectBatchAsync(eligible, Volatile.Read(ref _lastAttemptedId), options.StockBatchSize, ct);

        MessagingMetrics.NotificationRow("direct_stock", "selected", ids.Length);
        int processed = 0;
        int attempted = 0;
        foreach (int id in ids)
        {
            ct.ThrowIfCancellationRequested();
            if (started.Elapsed >= budget)
                break;
            attempted++;
            // Advance after admission, including failed rows; unattempted rows remain eligible.
            Volatile.Write(ref _lastAttemptedId, id);
            try
            {
                if (await ProcessAsync(db, id, ct))
                {
                    processed++;
                    MessagingMetrics.NotificationRow("direct_stock", "disposed");
                }
                else
                {
                    MessagingMetrics.NotificationRow("direct_stock", "stale");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A failed row rolls back; a later scheduled pass can retry it.
                MessagingMetrics.NotificationRow("direct_stock", "disposition_failed");
                Logger.LogWarning("Stock subscription processing failed. Row={RowId}; ErrorType={ErrorType}",
                    id, ex.GetType().Name);
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }

        MessagingMetrics.NotificationRow("direct_stock", "deferred_budget", ids.Length - attempted);
        return processed;
    }

    internal static async Task<int[]> SelectBatchAsync(IQueryable<BackInStockSubscription> eligible,
        int afterId, int limit, CancellationToken ct)
    {
        var tail = await eligible.Where(x => x.Id > afterId)
            .OrderBy(x => x.Id).Select(x => x.Id).Take(limit).ToArrayAsync(ct);
        if (tail.Length == limit || afterId == 0)
            return tail;

        var head = await eligible.Where(x => x.Id <= afterId)
            .OrderBy(x => x.Id).Select(x => x.Id).Take(limit - tail.Length).ToArrayAsync(ct);
        return [.. tail, .. head];
    }

    internal async Task<bool> ProcessAsync(SmartDbContext db, int id, CancellationToken ct)
    {
        DeliveryScope.EnsureClean(db);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var subscription = await StockNotificationEligibility.AvailableSubscriptions(db, DateTime.UtcNow)
            .AsNoTracking().AsNoCaching().SingleOrDefaultAsync(x => x.Id == id && x.QueuedOnUtc == null &&
                (x.Channel == StockNotificationChannel.InApp || x.Channel == StockNotificationChannel.Sms), ct);
        if (subscription == null)
        {
            return false;
        }

        var global = await settings.LoadSettingsAsync<CustomerNotificationSettings>(0);
        var store = await settings.LoadSettingsAsync<CustomerNotificationSettings>(subscription.StoreId);
        if (!StockNotificationPolicy.Allows(global, store, subscription.Channel))
        {
            return false;
        }

        var owned = db.BackInStockSubscriptions.Where(x => x.Id == id && x.Channel == subscription.Channel &&
            x.CustomerId == subscription.CustomerId && x.StoreId == subscription.StoreId &&
            x.ProductId == subscription.ProductId && x.QueuedOnUtc == null);
        var now = DateTime.UtcNow;
        if (subscription.Channel == StockNotificationChannel.InApp)
        {
            if (await owned.ExecuteDeleteAsync(ct) != 1)
            {
                return false;
            }

            db.CustomerNotifications.Add(new CustomerNotification
            {
                CustomerId = subscription.CustomerId,
                StoreId = subscription.StoreId,
                ProductId = subscription.ProductId,
                StockSubscriptionId = subscription.Id,
                Kind = CustomerNotificationKind.BackInStock,
                CreatedOnUtc = now
            });
        }
        else
        {
            if (await owned.ExecuteUpdateAsync(s => s.SetProperty(x => x.QueuedOnUtc, (DateTime?)now), ct) != 1)
            {
                return false;
            }

            var intent = new StockSmsIntent(id, subscription.CustomerId, subscription.StoreId,
                subscription.ProductId, now);
            OutboxPublisher.Stage(db, intent.Envelope(), MessageDestinations.StockSms);
        }

        await DeliveryScope.SaveStagedAsync(db, 1, ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
