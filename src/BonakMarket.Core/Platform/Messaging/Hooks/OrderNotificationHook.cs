using Microsoft.EntityFrameworkCore.ChangeTracking;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Data.Caching;
using BonakMarket.Data.Hooks;

namespace BonakMarket.Core.Messaging;

/// <summary>Stages order milestone records in the same native save, not an independent event callback.</summary>
[Important]
internal sealed class OrderNotificationHook(ISettingFactory settings,
    IOrderSmsNotificationStager smsStager = null) : AsyncDbSaveHook<Order>
{
    public override Task<HookResult> OnBeforeSaveAsync(IHookedEntity entry, CancellationToken cancelToken) =>
        Task.FromResult(HookResult.Ok);

    public override async Task OnBeforeSaveCompletedAsync(IEnumerable<IHookedEntity> entries, CancellationToken cancelToken)
    {
        // Individual hook exceptions are logged by the native processor; completion failures propagate.
        // Stage here so a failed insert cannot silently lose a milestone.
        foreach (var entry in entries)
        {
            cancelToken.ThrowIfCancellationRequested();
            if (entry.DbContext is SmartDbContext db && entry.Entity is Order order &&
                (entry.Entry.State == EfState.Added || entry.Entry.State == EfState.Modified))
            {
                await StageAsync(db, order, entry.Entry, cancelToken);
            }
        }
    }

    private async Task StageAsync(SmartDbContext db, Order order, EntityEntry entry, CancellationToken ct)
    {
        if (order.Deleted || order.CustomerId <= 0 || order.StoreId <= 0 || order.OrderGuid == Guid.Empty)
        {
            return;
        }

        bool inserted = entry.State == EfState.Added;
        if (!inserted && !HasMilestoneChange(entry))
        {
            return;
        }

        var global = await settings.LoadSettingsAsync<CustomerNotificationSettings>(0);
        if (!CustomerNotificationPolicy.AllowsAny(global, global) &&
            (smsStager == null || !OrderSmsNotificationPolicy.AllowsAny(global, global)))
        {
            return;
        }

        var store = await settings.LoadSettingsAsync<CustomerNotificationSettings>(order.StoreId);
        bool allowInApp = CustomerNotificationPolicy.AllowsAny(global, store);
        bool allowSms = smsStager != null && OrderSmsNotificationPolicy.AllowsAny(global, store);
        if (!allowInApp && !allowSms)
        {
            return;
        }

        var current = OrderNotificationState.From(order);
        OrderNotificationState previous = null;
        if (!inserted)
        {
            // Use persisted values, not a possibly stale tracked original snapshot.
            previous = await db.Orders.AsNoTracking().AsNoCaching()
                .Where(x => x.Id == order.Id && x.OrderGuid == order.OrderGuid &&
                    x.CustomerId == order.CustomerId && x.StoreId == order.StoreId && !x.Deleted)
                .Select(x => new OrderNotificationState(x.OrderStatusId, x.PaymentStatusId,
                    x.ShippingStatusId, x.PaidDateUtc, x.OrderTotal))
                .SingleOrDefaultAsync(ct);
            if (previous == null)
            {
                return;
            }

            current = ApplyModifiedValues(entry, previous, current);
        }

        var detected = OrderNotificationMilestones.Detect(current, previous).ToArray();
        var kinds = detected.Where(kind => CustomerNotificationPolicy.Allows(global, store, kind)).ToArray();
        var smsKinds = allowSms
            ? detected.Where(kind => OrderSmsNotificationPolicy.Allows(global, store, kind)).ToArray()
            : Array.Empty<CustomerNotificationKind>();
        if ((kinds.Length == 0 && smsKinds.Length == 0) || !await CustomerNotificationQueries.EligibleCustomers(db)
            .AsNoTracking().AsNoCaching().AnyAsync(x => x.Id == order.CustomerId, ct))
        {
            return;
        }

        if (smsKinds.Length > 0 &&
            await CustomerNotificationPreferenceStorage.ReadOrderSmsAsync(db, order.CustomerId, order.StoreId, ct) == true)
        {
            bool paidPlacement = smsKinds.Contains(CustomerNotificationKind.OrderPlaced) &&
                detected.Contains(CustomerNotificationKind.PaymentConfirmed);
            foreach (var kind in smsKinds)
            {
                if (paidPlacement && kind == CustomerNotificationKind.PaymentConfirmed)
                {
                    continue;
                }

                smsStager.Stage(db, order, kind, paidPlacement && kind == CustomerNotificationKind.OrderPlaced);
            }
        }

        // Read the committed in-app choice only for eligible milestones, before deduplication.
        if (kinds.Length == 0 ||
            await CustomerNotificationPreferenceStorage.ReadOrderStatusAsync(db, order.CustomerId, order.StoreId, ct) != true)
        {
            return;
        }

        var existing = inserted ? new HashSet<CustomerNotificationKind>() :
            (await db.CustomerNotifications.AsNoTracking().AsNoCaching()
                .Where(x => x.OrderId == order.Id && kinds.Contains(x.Kind))
                .Select(x => x.Kind).ToListAsync(ct)).ToHashSet();

        foreach (var pending in db.ChangeTracker.Entries<CustomerNotification>()
            .Where(x => x.State == EfState.Added && (ReferenceEquals(x.Entity.Order, order) ||
                (!inserted && x.Entity.OrderId == order.Id))))
        {
            existing.Add(pending.Entity.Kind);
        }

        var now = DateTime.UtcNow;
        foreach (var kind in kinds.Where(existing.Add))
        {
            // The navigation enables EF key fix-up for an order inserted in the same save.
            db.CustomerNotifications.Add(new CustomerNotification
            {
                Order = order,
                CustomerId = order.CustomerId,
                StoreId = order.StoreId,
                Kind = kind,
                CreatedOnUtc = now
            });
        }
    }

    private static bool HasMilestoneChange(EntityEntry entry) =>
        entry.Property(nameof(Order.OrderStatusId)).IsModified ||
        entry.Property(nameof(Order.PaymentStatusId)).IsModified ||
        entry.Property(nameof(Order.ShippingStatusId)).IsModified ||
        entry.Property(nameof(Order.PaidDateUtc)).IsModified;

    private static OrderNotificationState ApplyModifiedValues(EntityEntry entry,
        OrderNotificationState previous, OrderNotificationState current) => new(
            entry.Property(nameof(Order.OrderStatusId)).IsModified ? current.OrderStatusId : previous.OrderStatusId,
            entry.Property(nameof(Order.PaymentStatusId)).IsModified ? current.PaymentStatusId : previous.PaymentStatusId,
            entry.Property(nameof(Order.ShippingStatusId)).IsModified ? current.ShippingStatusId : previous.ShippingStatusId,
            entry.Property(nameof(Order.PaidDateUtc)).IsModified ? current.PaidDateUtc : previous.PaidDateUtc,
            entry.Property(nameof(Order.OrderTotal)).IsModified ? current.OrderTotal : previous.OrderTotal);
}
