using BonakMarket.Core.Common;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Data.Caching;

namespace BonakMarket.Core.Messaging;

/// <summary>Native customer attributes; exact scope, no ambient store or request collection cache.</summary>
internal static class CustomerNotificationPreferenceStorage
{
    internal const string OrderStatusKey = "Notifications.OrderStatus.InApp";

    internal static IQueryable<GenericAttribute> OrderStatus(SmartDbContext db, int customerId, int storeId)
        => db.GenericAttributes.Where(x => x.EntityId == customerId && x.KeyGroup == nameof(Customer)
            && x.StoreId == storeId && x.Key == OrderStatusKey);

    internal static async Task<bool?> ReadOrderStatusAsync(SmartDbContext db, int customerId, int storeId, CancellationToken ct)
    {
        var values = await OrderStatus(db, customerId, storeId).AsNoTracking().AsNoCaching()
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
