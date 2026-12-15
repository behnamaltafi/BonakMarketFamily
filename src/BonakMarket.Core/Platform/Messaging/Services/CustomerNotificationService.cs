using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Data.Caching;

namespace BonakMarket.Core.Messaging;

/// <inheritdoc/>
public sealed class CustomerNotificationService(SmartDbContext db) : ICustomerNotificationService
{
    /// <inheritdoc/>
    public IQueryable<CustomerNotification> Query(Customer customer, int storeId, bool? isRead = null)
    {
        var query = Owned(customer, storeId).AsNoTracking().AsNoCaching();
        if (isRead.HasValue)
        {
            query = query.Where(x => x.ReadOnUtc.HasValue == isRead.Value);
        }

        return query.OrderByDescending(x => x.CreatedOnUtc).ThenByDescending(x => x.Id);
    }

    /// <inheritdoc/>
    public Task<int> UnreadCountAsync(Customer customer, int storeId, CancellationToken ct = default) =>
        Owned(customer, storeId).AsNoTracking().AsNoCaching().CountAsync(x => !x.ReadOnUtc.HasValue, ct);

    /// <inheritdoc/>
    public async Task<bool> MarkReadAsync(Customer customer, int storeId, int id, CancellationToken ct = default)
    {
        var owned = Owned(customer, storeId).Where(x => x.Id == id);
        var now = DateTime.UtcNow;
        int changed = await owned.Where(x => !x.ReadOnUtc.HasValue)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.ReadOnUtc, (DateTime?)now), ct);
        return changed > 0 || await owned.AsNoTracking().AsNoCaching().AnyAsync(ct);
    }

    /// <inheritdoc/>
    public async Task MarkAllReadAsync(Customer customer, int storeId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        await Owned(customer, storeId).Where(x => !x.ReadOnUtc.HasValue)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.ReadOnUtc, (DateTime?)now), ct);
    }

    private IQueryable<CustomerNotification> Owned(Customer customer, int storeId)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(customer.Id);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        return CustomerNotificationQueries.Owned(db, customer.Id, storeId);
    }
}
