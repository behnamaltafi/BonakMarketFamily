using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Checkout.ShoppingLists;
using BonakMarket.Core.Data;
using BonakMarket.Core.Messaging;
using BonakMarket.Data.Caching;

namespace BonakMarket.Messaging.Services;

// Uses the existing owner/store/creation-time history index. The serializable
// disposition transaction protects the read range and new history insert together.
internal static class ShoppingListNotificationThrottle
{
    internal static IQueryable<CustomerNotification> History(IQueryable<CustomerNotification> query) =>
        query.Where(x => x.ShoppingListObservationRevision.HasValue &&
            (x.Kind == CustomerNotificationKind.ShoppingListBackInStock ||
             x.Kind == CustomerNotificationKind.ShoppingListPriceDrop ||
             x.Kind == CustomerNotificationKind.ShoppingListDiscount));

    internal static async Task<IReadOnlyList<ShoppingListAlertKind>> AllowAsync(SmartDbContext db,
        int customerId, int storeId, int productId, DateTime now, IReadOnlyList<ShoppingListAlertKind> kinds,
        NotificationProcessingOptions options, CancellationToken ct)
    {
        if (kinds.Count == 0)
            return kinds;

        if (db.Database.CurrentTransaction == null)
            throw new InvalidOperationException("Notification limits require the disposition transaction.");

        var since = now.AddDays(-1);
        var recent = History(db.CustomerNotifications.AsNoTracking().AsNoCaching())
            .Where(x => x.CustomerId == customerId && x.StoreId == storeId && x.CreatedOnUtc >= since);
        int used = await recent.OrderByDescending(x => x.CreatedOnUtc).ThenByDescending(x => x.Id)
            .Select(x => x.Id).Take(options.DailyLimit).CountAsync(ct);
        int remaining = options.DailyLimit - used;
        if (remaining <= 0)
            return Array.Empty<ShoppingListAlertKind>();

        var cooldown = now.AddHours(-options.CooldownHours);
        var productKinds = await recent.Where(x => x.ProductId == productId && x.CreatedOnUtc >= cooldown)
            .Select(x => x.Kind).Distinct().ToArrayAsync(ct);
        return Select(kinds, productKinds, remaining);
    }

    // Price and discount are one promotional family; availability is independent.
    // Product-level grouping deliberately also covers different quantities/variants.
    internal static IReadOnlyList<ShoppingListAlertKind> Select(IReadOnlyList<ShoppingListAlertKind> kinds,
        IReadOnlyCollection<CustomerNotificationKind> recentProductKinds, int remaining)
    {
        var allowed = new List<ShoppingListAlertKind>(2);
        foreach (var kind in kinds)
        {
            if (allowed.Count >= remaining)
                break;
            bool stock = kind == ShoppingListAlertKind.BackInStock;
            bool blocked = stock
                ? recentProductKinds.Contains(CustomerNotificationKind.ShoppingListBackInStock)
                : recentProductKinds.Contains(CustomerNotificationKind.ShoppingListPriceDrop) ||
                  recentProductKinds.Contains(CustomerNotificationKind.ShoppingListDiscount);
            if (!blocked)
                allowed.Add(kind);
        }
        return allowed;
    }
}
