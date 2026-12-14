using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Messaging;
using BonakMarket.Domain;

namespace BonakMarket.Core.Catalog.Products;

/// <summary>Explicit customer/store product visibility for private stock notifications.</summary>
public static class StockNotificationEligibility
{
    /// <summary>Strict product detail visibility, independent of ambient request or bypass settings.</summary>
    public static IQueryable<Product> VisibleProducts(SmartDbContext db, int customerId, int storeId, DateTime now)
    {
        var roles = db.Customers.Where(x => x.Id == customerId && x.Active && !x.Deleted && !x.IsSystemAccount)
            .SelectMany(x => x.CustomerRoleMappings).Where(x => x.CustomerRole.Active).Select(x => x.CustomerRoleId);
        string name = NamedEntity.GetEntityName<Product>();
        var acl = db.AclRecords.Where(x => x.EntityName == name && roles.Contains(x.CustomerRoleId))
            .Select(x => x.EntityId);
        var stores = db.StoreMappings.Where(x => x.EntityName == name && x.StoreId == storeId)
            .Select(x => x.EntityId);
        return db.Products.ApplyStandardFilter().Where(x => !x.Deleted &&
            (x.Visibility == ProductVisibility.Full || x.Visibility == ProductVisibility.SearchResults ||
                x.Visibility == ProductVisibility.ProductPage) &&
            (x.AvailableStartDateTimeUtc == null || x.AvailableStartDateTimeUtc <= now) &&
            (x.AvailableEndDateTimeUtc == null || x.AvailableEndDateTimeUtc >= now) &&
            (!x.SubjectToAcl || acl.Contains(x.Id)) && (!x.LimitedToStores || stores.Contains(x.Id)));
    }

    /// <summary>Registered active customer, matching the native private notification boundary.</summary>
    public static IQueryable<Customer> EligibleCustomers(SmartDbContext db)
        => CustomerNotificationQueries.EligibleCustomers(db);

    /// <summary>Uses the native stock subscription eligibility rule, excluding the stock amount.</summary>
    public static IQueryable<Product> SubscribableProducts(IQueryable<Product> products)
        => products.Where(x => x.ManageInventoryMethodId == (int)ManageInventoryMethod.ManageStock &&
            x.BackorderModeId == (int)BackorderMode.NoBackorders && x.AllowBackInStockSubscriptions);
}
