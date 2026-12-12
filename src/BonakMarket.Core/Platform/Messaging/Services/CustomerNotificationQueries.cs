using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;

namespace BonakMarket.Core.Messaging;

internal static class CustomerNotificationQueries
{
    internal static IQueryable<Customer> EligibleCustomers(SmartDbContext db) =>
        db.Customers.Where(x => x.Active && !x.Deleted && !x.IsSystemAccount &&
            x.CustomerRoleMappings.Any(r => r.CustomerRole.Active &&
                r.CustomerRole.SystemName == SystemCustomerRoleNames.Registered));

    internal static IQueryable<CustomerNotification> Owned(SmartDbContext db, int customerId, int storeId)
    {
        var orders = db.Orders.Where(x => !x.Deleted && x.CustomerId == customerId && x.StoreId == storeId);
        return db.CustomerNotifications.Where(x => x.CustomerId == customerId && x.StoreId == storeId &&
            orders.Any(o => o.Id == x.OrderId) && EligibleCustomers(db).Any(c => c.Id == customerId));
    }
}
