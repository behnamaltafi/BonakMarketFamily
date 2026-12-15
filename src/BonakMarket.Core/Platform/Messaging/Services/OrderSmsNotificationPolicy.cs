using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Data.Caching;

namespace BonakMarket.Core.Messaging;

/// <summary>Shared transactional SMS policy; in-app choices never gate SMS.</summary>
public static class OrderSmsNotificationPolicy
{
    private static readonly CustomerNotificationKind[] Kinds = Enum.GetValues<CustomerNotificationKind>();

    /// <summary>Checks the global ceiling and effective store event/channel switches.</summary>
    public static bool Allows(CustomerNotificationSettings global, CustomerNotificationSettings store,
        CustomerNotificationKind kind)
        => global.Enabled && store.Enabled && global.SmsEnabled && store.SmsEnabled &&
            AllowsKind(global, kind) && AllowsKind(store, kind);

    /// <summary>Checks whether any supported order SMS event is allowed.</summary>
    public static bool AllowsAny(CustomerNotificationSettings global, CustomerNotificationSettings store)
        => global.Enabled && store.Enabled && global.SmsEnabled && store.SmsEnabled &&
            Kinds.Any(kind => AllowsKind(global, kind) && AllowsKind(store, kind));

    /// <summary>Returns a currently eligible, owned order for dispatch, or null to suppress.</summary>
    public static async Task<Order> GetDispatchOrderAsync(SmartDbContext db, ISettingFactory settings,
        Guid orderGuid, int customerId, int storeId, CustomerNotificationKind kind, CancellationToken ct)
    {
        if (orderGuid == Guid.Empty || customerId <= 0 || storeId <= 0)
        {
            return null;
        }

        var global = await settings.LoadSettingsAsync<CustomerNotificationSettings>(0);
        if (!Allows(global, global, kind))
        {
            return null;
        }

        var store = await settings.LoadSettingsAsync<CustomerNotificationSettings>(storeId);
        if (!Allows(global, store, kind) ||
            await CustomerNotificationPreferenceStorage.ReadOrderSmsAsync(db, customerId, storeId, ct) != true ||
            !await CustomerNotificationQueries.EligibleCustomers(db).AsNoTracking().AsNoCaching()
                .AnyAsync(x => x.Id == customerId, ct) ||
            !await db.Stores.AsNoTracking().AsNoCaching().AnyAsync(x => x.Id == storeId, ct))
        {
            return null;
        }

        var order = await db.Orders.AsNoTracking().AsNoCaching()
            .SingleOrDefaultAsync(x => x.OrderGuid == orderGuid && x.CustomerId == customerId &&
                x.StoreId == storeId && !x.Deleted, ct);
        return order != null && IsCurrent(order, kind) ? order : null;
    }

    /// <summary>Checks actual positive payment confirmation, not merely order completion.</summary>
    public static bool HasConfirmedPayment(Order order)
        => OrderNotificationState.From(order).IsPaid && order.OrderTotal > 0m;

    internal static bool IsCurrent(Order order, CustomerNotificationKind kind)
    {
        var state = OrderNotificationState.From(order);
        if (state.IsCancelled)
        {
            return kind == CustomerNotificationKind.OrderCancelled;
        }

        return kind switch
        {
            CustomerNotificationKind.OrderPlaced => !state.IsDelivered,
            CustomerNotificationKind.PaymentConfirmed => HasConfirmedPayment(order) && !state.IsDelivered,
            CustomerNotificationKind.OrderShipped => state.IsShipped,
            CustomerNotificationKind.OrderDelivered => state.IsDelivered,
            _ => false
        };
    }

    private static bool AllowsKind(CustomerNotificationSettings settings, CustomerNotificationKind kind) => kind switch
    {
        CustomerNotificationKind.OrderPlaced => settings.OrderPlacedSms,
        CustomerNotificationKind.PaymentConfirmed => settings.PaymentConfirmedSms,
        CustomerNotificationKind.OrderShipped => settings.OrderShippedSms,
        CustomerNotificationKind.OrderDelivered => settings.OrderDeliveredSms,
        CustomerNotificationKind.OrderCancelled => settings.OrderCancelledSms,
        _ => false
    };
}
