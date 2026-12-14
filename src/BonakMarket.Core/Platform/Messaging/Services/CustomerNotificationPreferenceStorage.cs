using BonakMarket.Core.Common;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Data.Caching;

namespace BonakMarket.Core.Messaging;

/// <summary>Native customer attributes; exact scope, no ambient store or request collection cache.</summary>
internal static class CustomerNotificationPreferenceStorage
{
    internal const string OrderStatusKey = "Notifications.OrderStatus.InApp";
    internal const string OrderSmsKey = "Notifications.OrderStatus.Sms";

    internal static IQueryable<GenericAttribute> OrderStatus(SmartDbContext db, int customerId, int storeId)
        => ForKey(db, customerId, storeId, OrderStatusKey);

    internal static IQueryable<GenericAttribute> ForKey(SmartDbContext db, int customerId, int storeId, string key)
        => db.GenericAttributes.Where(x => x.EntityId == customerId && x.KeyGroup == nameof(Customer)
            && x.StoreId == storeId && x.Key == key);

    internal static Task<bool?> ReadOrderStatusAsync(SmartDbContext db, int customerId, int storeId, CancellationToken ct)
        => ReadAsync(db, customerId, storeId, OrderStatusKey, ct);

    internal static Task<bool?> ReadOrderSmsAsync(SmartDbContext db, int customerId, int storeId, CancellationToken ct)
        => ReadAsync(db, customerId, storeId, OrderSmsKey, ct);

    internal static async Task<bool?> ReadAsync(SmartDbContext db, int customerId, int storeId, string key, CancellationToken ct)
    {
        var values = await ForKey(db, customerId, storeId, key).AsNoTracking().AsNoCaching()
            .Select(x => x.Value).Take(2).ToListAsync(ct);
        return ReadValue(values);
    }

    internal static bool? ReadValue(IReadOnlyList<string> values)
    {
        // Missing preferences preserve existing behavior. Ambiguous data fails closed.
        if (values.Count == 0)
        {
            return true;
        }

        return values.Count == 1 && bool.TryParse(values[0], out bool enabled) ? enabled : null;
    }
}
