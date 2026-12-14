using System.Data;
using BonakMarket.Core.Common;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Data.Caching;

namespace BonakMarket.Core.Messaging;

/// <inheritdoc/>
public sealed class CustomerNotificationPreferenceService(IDbContextFactory<SmartDbContext> factory,
    ISettingFactory settings) : ICustomerNotificationPreferenceService
{
    /// <inheritdoc/>
    public async Task<CustomerNotificationPreference> GetOrderStatusAsync(Customer customer, int storeId, CancellationToken ct = default)
    {
        ValidateScope(customer, storeId);
        await using var db = await factory.CreateDbContextAsync(ct);
        if (!await IsEligibleAsync(db, customer.Id, storeId, ct))
        {
            return null;
        }

        bool enabled = await CustomerNotificationPreferenceStorage.ReadOrderStatusAsync(db, customer.Id, storeId, ct)
            ?? throw new CustomerNotificationPreferenceConflictException();
        return new(enabled, await IsAllowedAsync(storeId));
    }

    /// <inheritdoc/>
    public async Task<CustomerNotificationPreference> SetOrderStatusAsync(Customer customer, int storeId, bool enabled, CancellationToken ct = default)
    {
        ValidateScope(customer, storeId);
        bool allowed = await IsAllowedAsync(storeId);
        await using var db = await factory.CreateDbContextAsync(ct);
        // Protect first writes as well as replacements; the native table has no unique owner/key/store index.
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await IsEligibleAsync(db, customer.Id, storeId, ct))
        {
            return null;
        }

        try
        {
            var rows = await CustomerNotificationPreferenceStorage.OrderStatus(db, customer.Id, storeId)
                .AsTracking().AsNoCaching().Take(2).ToListAsync(ct);
            bool current = CustomerNotificationPreferenceStorage.ReadValue(rows.Select(x => x.Value).ToArray())
                ?? throw new CustomerNotificationPreferenceConflictException();

            if (current != enabled)
            {
                string value = enabled ? "true" : "false";
                if (rows.Count == 0)
                {
                    db.GenericAttributes.Add(new GenericAttribute
                    {
                        EntityId = customer.Id,
                        KeyGroup = nameof(Customer),
                        StoreId = storeId,
                        Key = CustomerNotificationPreferenceStorage.OrderStatusKey,
                        Value = value
                    });
                }
                else
                {
                    rows[0].Value = value;
                }

                await db.SaveChangesAsync(ct);
            }

            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new CustomerNotificationPreferenceConflictException();
        }
        catch (DbUpdateException ex) when (db.DataProvider.IsUniquenessViolationException(ex))
        {
            throw new CustomerNotificationPreferenceConflictException();
        }

        return new(enabled, allowed);
    }

    private async Task<bool> IsAllowedAsync(int storeId)
    {
        var global = await settings.LoadSettingsAsync<CustomerNotificationSettings>(0);
        if (!CustomerNotificationPolicy.AllowsAny(global, global))
        {
            return false;
        }

        var store = await settings.LoadSettingsAsync<CustomerNotificationSettings>(storeId);
        return CustomerNotificationPolicy.AllowsAny(global, store);
    }

    private static async Task<bool> IsEligibleAsync(SmartDbContext db, int customerId, int storeId, CancellationToken ct)
        => await CustomerNotificationQueries.EligibleCustomers(db).AsNoTracking().AsNoCaching()
            .AnyAsync(x => x.Id == customerId, ct)
            && await db.Stores.AsNoTracking().AsNoCaching().AnyAsync(x => x.Id == storeId, ct);

    private static void ValidateScope(Customer customer, int storeId)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(customer.Id);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
    }
}
