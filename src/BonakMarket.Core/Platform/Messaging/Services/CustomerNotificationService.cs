using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Security;
using BonakMarket.Data.Caching;

namespace BonakMarket.Core.Messaging;

/// <inheritdoc/>
public sealed class CustomerNotificationService(SmartDbContext db, IPermissionService permissions) : ICustomerNotificationService
{
    /// <inheritdoc/>
    public IQueryable<CustomerNotification> Query(Customer customer, int storeId, bool? isRead = null)
    {
        ValidateScope(customer, storeId);
        // Query returns IQueryable synchronously; use the native synchronous authorization API.
        bool allowList = permissions.Authorize(Permissions.Cart.AccessWishlist, customer);
        bool allowPrice = allowList && permissions.Authorize(Permissions.Catalog.DisplayPrice, customer);
        var query = CustomerNotificationQueries.Owned(db, customer.Id, storeId, allowList, allowPrice)
            .AsNoTracking().AsNoCaching();
        if (isRead.HasValue)
        {
            query = query.Where(x => x.ReadOnUtc.HasValue == isRead.Value);
        }

        return query.OrderByDescending(x => x.CreatedOnUtc).ThenByDescending(x => x.Id);
    }

    /// <inheritdoc/>
    public async Task<int> UnreadCountAsync(Customer customer, int storeId, CancellationToken ct = default) =>
        await (await OwnedAsync(customer, storeId)).AsNoTracking().AsNoCaching().CountAsync(x => !x.ReadOnUtc.HasValue, ct);

    /// <inheritdoc/>
    public async Task<bool> MarkReadAsync(Customer customer, int storeId, int id, CancellationToken ct = default)
    {
        var owned = (await OwnedAsync(customer, storeId)).Where(x => x.Id == id);
        var now = DateTime.UtcNow;
        int changed = await owned.Where(x => !x.ReadOnUtc.HasValue)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.ReadOnUtc, (DateTime?)now), ct);
        return changed > 0 || await owned.AsNoTracking().AsNoCaching().AnyAsync(ct);
    }

    /// <inheritdoc/>
    public async Task MarkAllReadAsync(Customer customer, int storeId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        await (await OwnedAsync(customer, storeId)).Where(x => !x.ReadOnUtc.HasValue)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.ReadOnUtc, (DateTime?)now), ct);
    }

    private async Task<IQueryable<CustomerNotification>> OwnedAsync(Customer customer, int storeId)
    {
        ValidateScope(customer, storeId);
        bool allowList = await permissions.AuthorizeAsync(Permissions.Cart.AccessWishlist, customer);
        bool allowPrice = allowList && await permissions.AuthorizeAsync(Permissions.Catalog.DisplayPrice, customer);
        return CustomerNotificationQueries.Owned(db, customer.Id, storeId, allowList, allowPrice);
    }

    private static void ValidateScope(Customer customer, int storeId)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(customer.Id);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
    }
}
