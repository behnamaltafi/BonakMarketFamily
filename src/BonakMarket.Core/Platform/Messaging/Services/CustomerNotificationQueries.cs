using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;

namespace BonakMarket.Core.Messaging;

internal static class CustomerNotificationQueries
{
    internal static IQueryable<Customer> EligibleCustomers(SmartDbContext db) =>
        db.Customers.Where(x => x.Active && !x.Deleted && !x.IsSystemAccount &&
            x.CustomerRoleMappings.Any(r => r.CustomerRole.Active &&
                r.CustomerRole.SystemName == SystemCustomerRoleNames.Registered));

    internal static IQueryable<CustomerNotification> Owned(SmartDbContext db, int customerId, int storeId,
        bool allowList = false, bool allowPrice = false)
    {
        var orders = db.Orders.Where(x => !x.Deleted && x.CustomerId == customerId && x.StoreId == storeId);
        var products = StockNotificationEligibility.VisibleProducts(db, customerId, storeId, DateTime.UtcNow);
        return db.CustomerNotifications.Where(x =>
            x.CustomerId == customerId && x.StoreId == storeId &&
            EligibleCustomers(db).Any(c => c.Id == customerId) &&
            (
                (x.OrderId.HasValue && orders.Any(o => o.Id == x.OrderId) &&
                    (x.Kind == CustomerNotificationKind.OrderPlaced ||
                     x.Kind == CustomerNotificationKind.PaymentConfirmed ||
                     x.Kind == CustomerNotificationKind.OrderShipped ||
                     x.Kind == CustomerNotificationKind.OrderDelivered ||
                     x.Kind == CustomerNotificationKind.OrderCancelled))
                ||
                (!x.OrderId.HasValue && x.ProductId.HasValue &&
                    db.Stores.Any(s => s.Id == storeId) && products.Any(p => p.Id == x.ProductId) &&
                    (
                        (x.Kind == CustomerNotificationKind.BackInStock && x.StockSubscriptionId.HasValue)
                        ||
                        (allowList && !x.StockSubscriptionId.HasValue &&
                            x.ShoppingListId.HasValue && x.ShoppingListItemId.HasValue &&
                            x.ShoppingListObservationRevision.HasValue &&
                            (x.Kind == CustomerNotificationKind.ShoppingListBackInStock ||
                                (allowPrice &&
                                    (x.Kind == CustomerNotificationKind.ShoppingListPriceDrop ||
                                     x.Kind == CustomerNotificationKind.ShoppingListDiscount))))
                    )
                )
            ));
    }
}
