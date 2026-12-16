using System.Data;
using System.Diagnostics;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Checkout.ShoppingLists;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Messaging;
using BonakMarket.Core.Security;
using BonakMarket.Data.Caching;
using BonakMarket.Messaging.Configuration;
using BonakMarket.Messaging.Monitoring;

namespace BonakMarket.Messaging.Services;

/// <summary>Bounded native scheduler pass over explicitly opted-in saved selections.</summary>
public sealed class ShoppingListNotificationBatchProcessor(IDbContextFactory<SmartDbContext> factory,
    ISettingFactory settings, ShoppingListObservationEvaluator evaluator, IPermissionService permissions)
{
    internal static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);
    private static readonly ShoppingListNotificationPreferences All = new(true, true, true);
    private static readonly ShoppingListObservationSample Unknown = new(null, null, null, null);
    private const string PolicyRevisionKey = "customernotificationsettings.listpolicyrevision";
    // A small process-local cursor prevents poison rows from monopolizing a bounded pass.
    private static ScanPosition _lastAttempted;
    private sealed record ScanPosition(DateTime DueUtc, int ItemId);

    /// <summary>Native task logger.</summary>
    public ILogger Logger { get; set; } = NullLogger.Instance;

    internal async Task<int> RunAsync(CancellationToken ct)
    {
        var global = await settings.LoadSettingsAsync<CustomerNotificationSettings>(0);
        if (!ShoppingListNotificationPolicy.Any(ShoppingListNotificationPolicy.Effective(global, global, All)))
            return 0;

        var options = NotificationProcessingOptions.From(await settings.LoadSettingsAsync<MessagingSettings>(0));
        var timeBudget = TimeSpan.FromSeconds(options.PassSeconds);
        await using var db = await factory.CreateDbContextAsync(ct);
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer")
            return 0;

        DeliveryScope.EnsureClean(db);
        var started = Stopwatch.StartNew();
        var stores = await db.Stores.AsNoTracking().AsNoCaching().Select(x => x.Id).ToArrayAsync(ct);
        var policies = new Dictionary<int, ShoppingListNotificationPreferences>();
        foreach (var storeId in stores)
        {
            ct.ThrowIfCancellationRequested();
            if (started.Elapsed >= timeBudget)
                return 0;
            var store = await settings.LoadSettingsAsync<CustomerNotificationSettings>(storeId);
            var allowed = ShoppingListNotificationPolicy.Effective(global, store, All);
            if (ShoppingListNotificationPolicy.Any(allowed))
                policies.Add(storeId, allowed);
        }
        if (policies.Count == 0)
            return 0;

        var stockStores = policies.Where(x => x.Value.BackInStock).Select(x => x.Key).ToArray();
        var priceStores = policies.Where(x => x.Value.PriceDrop).Select(x => x.Key).ToArray();
        var discountStores = policies.Where(x => x.Value.Discount).Select(x => x.Key).ToArray();
        var due = Due(db, DateTime.UtcNow, stockStores, priceStores, discountStores);
        var position = Volatile.Read(ref _lastAttempted);
        var candidates = await SelectBatchAsync(due, position?.DueUtc, position?.ItemId ?? 0, options.ListBatchSize, ct);
        MessagingMetrics.NotificationRow("saved_list", "selected", candidates.Length);
        if (candidates.Length > 0)
            MessagingMetrics.NotificationOldestDue("saved_list", (DateTime.UtcNow - candidates.Min(x => x.DueUtc)).TotalSeconds);
        int processed = 0;
        int attempted = 0;
        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            if (started.Elapsed >= timeBudget)
                break;
            attempted++;
            Volatile.Write(ref _lastAttempted, new ScanPosition(candidate.DueUtc, candidate.Item.Id));

            var policy = policies[candidate.List.StoreId];
            var requested = Requested(candidate.List);
            var allowed = new ShoppingListNotificationPreferences(policy.BackInStock && requested.BackInStock,
                policy.PriceDrop && requested.PriceDrop, policy.Discount && requested.Discount);
            var sample = Unknown;
            try
            {
                sample = await evaluator.EvaluateAsync(candidate.Item, candidate.List.CustomerId,
                    candidate.List.StoreId, allowed, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Defer this selection, clearing unverifiable baselines; it must not starve other due rows.
                MessagingMetrics.NotificationRow("saved_list", "evaluation_failed");
                Logger.LogWarning("Saved-list evaluation failed. Item={ItemId}; ErrorType={ErrorType}",
                    candidate.Item.Id, ex.GetType().Name);
            }

            try
            {
                ct.ThrowIfCancellationRequested();
                if (await PersistAsync(db, candidate, allowed, global.ListPolicyRevision, sample, ct, options))
                    processed++;
                else
                    MessagingMetrics.NotificationRow("saved_list", "stale");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                MessagingMetrics.NotificationRow("saved_list", "disposition_failed");
                Logger.LogWarning("Saved-list disposition failed. Item={ItemId}; ErrorType={ErrorType}",
                    candidate.Item.Id, ex.GetType().Name);
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
        MessagingMetrics.NotificationRow("saved_list", "deferred_budget", candidates.Length - attempted);
        return processed;
    }

    internal static IQueryable<ShoppingListNotificationCandidate> Due(SmartDbContext db, DateTime now,
        int[] stockStores, int[] priceStores, int[] discountStores)
    {
        var lists = db.ShoppingLists.AsNoTracking().AsNoCaching().Where(x =>
            (x.NotifyBackInStock && stockStores.Contains(x.StoreId)) ||
            (x.NotifyPriceDrop && priceStores.Contains(x.StoreId)) ||
            (x.NotifyDiscount && discountStores.Contains(x.StoreId)));
        var eligible = StockNotificationEligibility.EligibleCustomers(db).AsNoTracking().AsNoCaching();
        return from list in lists
               join customer in eligible on list.CustomerId equals customer.Id
               join item in db.ShoppingListItems.AsNoTracking().AsNoCaching() on list.Id equals item.ShoppingListId
               join state in db.ShoppingListObservations.AsNoTracking().AsNoCaching()
                   on item.Id equals state.ShoppingListItemId into states
               from state in states.DefaultIfEmpty()
               let due = state == null ? item.CreatedOnUtc : state.NextCheckUtc
               where due <= now
               orderby due, item.Id
               select new ShoppingListNotificationCandidate(item, list, state == null ? (Guid?)null : state.Revision, due);
    }

    internal static async Task<ShoppingListNotificationCandidate[]> SelectBatchAsync(
        IQueryable<ShoppingListNotificationCandidate> due, DateTime? afterDue, int afterId, int limit, CancellationToken ct)
    {
        if (!afterDue.HasValue)
            return await due.Take(limit).ToArrayAsync(ct);

        var date = afterDue.Value;
        var tail = await due.Where(x => x.DueUtc > date || x.DueUtc == date && x.Item.Id > afterId)
            .Take(limit).ToArrayAsync(ct);
        if (tail.Length == limit)
            return tail;

        var head = await due.Where(x => x.DueUtc < date || x.DueUtc == date && x.Item.Id <= afterId)
            .Take(limit - tail.Length).ToArrayAsync(ct);
        // A concurrent observation may move a row across the cursor between the two reads.
        // Keep only one attempt per item per pass; PersistAsync still checks the revision.
        var selected = tail.Select(x => x.Item.Id).ToHashSet();
        return [.. tail, .. head.Where(x => selected.Add(x.Item.Id))];
    }

    internal async Task<bool> PersistAsync(SmartDbContext db, ShoppingListNotificationCandidate candidate,
        ShoppingListNotificationPreferences evaluated, string policyRevision, ShoppingListObservationSample sample, CancellationToken ct,
        NotificationProcessingOptions options = null)
    {
        DeliveryScope.EnsureClean(db);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var list = await db.ShoppingLists.AsNoTracking().AsNoCaching().SingleOrDefaultAsync(x =>
            x.Id == candidate.List.Id && x.CustomerId == candidate.List.CustomerId &&
            x.StoreId == candidate.List.StoreId && x.UpdatedOnUtc == candidate.List.UpdatedOnUtc, ct);
        var item = await db.ShoppingListItems.AsNoTracking().AsNoCaching().SingleOrDefaultAsync(x =>
            x.Id == candidate.Item.Id && x.ShoppingListId == candidate.List.Id &&
            x.ProductId == candidate.Item.ProductId && x.Quantity == candidate.Item.Quantity &&
            x.SelectionKey == candidate.Item.SelectionKey && x.UpdatedOnUtc == candidate.Item.UpdatedOnUtc, ct);
        if (list == null || item == null)
            return false;

        var global = await settings.LoadSettingsAsync<CustomerNotificationSettings>(0);
        var store = await settings.LoadSettingsAsync<CustomerNotificationSettings>(list.StoreId);
        var enabled = ShoppingListNotificationPolicy.Effective(global, store, Requested(list));
        if (!ShoppingListNotificationPolicy.Any(enabled) || enabled != evaluated ||
            !string.Equals(global.ListPolicyRevision, policyRevision, StringComparison.Ordinal))
            return false;

        // Verify the admin epoch directly under the transaction, not just against cached settings.
        var epochs = await db.Settings.AsNoTracking().AsNoCaching()
            .Where(x => x.StoreId == 0 && x.Name.ToLower() == PolicyRevisionKey)
            .Select(x => x.Value).Take(2).ToArrayAsync(ct);
        if (epochs.Length > 1 || !string.Equals(epochs.SingleOrDefault() ?? string.Empty,
                policyRevision ?? string.Empty, StringComparison.Ordinal))
            return false;

        var state = await db.ShoppingListObservations.AsTracking().AsNoCaching()
            .SingleOrDefaultAsync(x => x.ShoppingListItemId == item.Id, ct);
        if (state?.Revision != candidate.Revision)
            return false;
        if (state == null)
        {
            state = new ShoppingListObservation { ShoppingListItemId = item.Id };
            db.ShoppingListObservations.Add(state);
        }

        // Recheck identity, visibility and native permission before committing the observed result.
        var customer = await StockNotificationEligibility.EligibleCustomers(db).AsNoTracking().AsNoCaching()
            .IncludeCustomerRoles().SingleOrDefaultAsync(x => x.Id == list.CustomerId, ct);
        if (customer == null || !await db.Stores.AsNoTracking().AsNoCaching().AnyAsync(x => x.Id == list.StoreId, ct) ||
            !await StockNotificationEligibility.VisibleProducts(db, list.CustomerId, list.StoreId, DateTime.UtcNow)
                .AsNoTracking().AsNoCaching().AnyAsync(x => x.Id == item.ProductId && !x.DisableWishlistButton, ct) ||
            !await permissions.AuthorizeAsync(Permissions.Cart.AccessWishlist, customer) ||
            !await permissions.AuthorizeAsync(Permissions.Cart.AccessShoppingCart, customer))
        {
            sample = Unknown;
        }
        else if ((enabled.PriceDrop || enabled.Discount) &&
            !await permissions.AuthorizeAsync(Permissions.Catalog.DisplayPrice, customer))
        {
            sample = sample with { UnitPrice = null, Discounted = null, PriceBasis = null };
        }

        var now = DateTime.UtcNow;
        var kinds = ShoppingListObservationTransitions.Advance(state, sample, enabled, NextDueUtc(now), policyRevision);
        options ??= NotificationProcessingOptions.From(new MessagingSettings());
        var allowedKinds = await ShoppingListNotificationThrottle.AllowAsync(db, list.CustomerId, list.StoreId,
            item.ProductId, now, kinds, options, ct);
        foreach (var kind in allowedKinds)
        {
            db.CustomerNotifications.Add(new CustomerNotification
            {
                CustomerId = list.CustomerId, StoreId = list.StoreId, ProductId = item.ProductId,
                ShoppingListId = list.Id, ShoppingListItemId = item.Id, ShoppingListObservationRevision = state.Revision,
                Kind = NotificationKind(kind), CreatedOnUtc = now
            });
        }

        await DeliveryScope.SaveStagedAsync(db, 1 + allowedKinds.Count, ct);
        await tx.CommitAsync(ct);
        MessagingMetrics.NotificationRow("saved_list", "observed");
        MessagingMetrics.NotificationRow("saved_list", "created", allowedKinds.Count);
        MessagingMetrics.NotificationRow("saved_list", "suppressed", kinds.Count - allowedKinds.Count);
        return true;
    }

    // Align with the native default cron boundary; now + 30 minutes would
    // miss the next run because this row is processed after the cron tick.
    internal static DateTime NextDueUtc(DateTime now) =>
        new(now.Ticks - now.Ticks % Interval.Ticks + Interval.Ticks, DateTimeKind.Utc);

    private static ShoppingListNotificationPreferences Requested(ShoppingList list) =>
        new(list.NotifyBackInStock, list.NotifyPriceDrop, list.NotifyDiscount);

    private static CustomerNotificationKind NotificationKind(ShoppingListAlertKind kind) => kind switch
    {
        ShoppingListAlertKind.BackInStock => CustomerNotificationKind.ShoppingListBackInStock,
        ShoppingListAlertKind.PriceDrop => CustomerNotificationKind.ShoppingListPriceDrop,
        ShoppingListAlertKind.Discount => CustomerNotificationKind.ShoppingListDiscount,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
