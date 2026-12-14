using System.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Messaging;
using BonakMarket.Data.Caching;

namespace BonakMarket.Core.Catalog.Products;

public partial class StockSubscriptionService
{
    /// <inheritdoc/>
    public async Task<(StockChannelSelectionStatus Status, BackInStockSubscription Subscription)> SetChannelAsync(
        int productId, Customer customer, int storeId, StockNotificationChannel channel, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(customer);
        if (productId <= 0 || customer.Id <= 0 || storeId <= 0)
        {
            return (StockChannelSelectionStatus.NotFound, null);
        }

        if (_settings == null || !Enum.IsDefined(channel) ||
            _db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer")
        {
            return (StockChannelSelectionStatus.Unavailable, null);
        }

        if (channel != StockNotificationChannel.Email)
        {
            var global = await _settings.LoadSettingsAsync<CustomerNotificationSettings>(0);
            var store = await _settings.LoadSettingsAsync<CustomerNotificationSettings>(storeId);
            if (!StockNotificationPolicy.Allows(global, store, channel))
            {
                return (StockChannelSelectionStatus.Unavailable, null);
            }
        }

        var catalog = await _settings.LoadSettingsAsync<CatalogSettings>(storeId);
        if (_db.Database.CurrentTransaction != null || _db.ChangeTracker.HasChanges() ||
            System.Transactions.Transaction.Current != null)
        {
            throw new InvalidOperationException("Channel selection requires an independent unit of work.");
        }

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var owner = await StockNotificationEligibility.EligibleCustomers(_db).AsNoTracking().AsNoCaching()
                .SingleOrDefaultAsync(x => x.Id == customer.Id, ct);
            if (owner == null || !await _db.Stores.AsNoTracking().AsNoCaching().AnyAsync(x => x.Id == storeId, ct))
            {
                return (StockChannelSelectionStatus.NotFound, null);
            }

            var product = await StockNotificationEligibility.VisibleProducts(_db, owner.Id, storeId, DateTime.UtcNow)
                .AsNoTracking().AsNoCaching().SingleOrDefaultAsync(x => x.Id == productId, ct);
            if (product == null)
            {
                return (StockChannelSelectionStatus.NotFound, null);
            }

            var rows = await _db.BackInStockSubscriptions.AsTracking().AsNoCaching()
                .ApplyStandardFilter(productId, owner.Id, storeId).Take(2).ToListAsync(ct);
            if (rows.Count > 1 || rows.Any(x => !Enum.IsDefined(x.Channel)))
            {
                return (StockChannelSelectionStatus.Conflict, null);
            }

            var existing = rows.SingleOrDefault();
            if (existing?.Channel == channel)
            {
                return (StockChannelSelectionStatus.Success, existing);
            }

            if (!StockNotificationEligibility.CanSubscribe(product))
            {
                return (StockChannelSelectionStatus.NotEligible, null);
            }

            if (channel == StockNotificationChannel.Email &&
                (string.IsNullOrWhiteSpace(owner.Email) || !owner.Email.IsEmail() ||
                 owner.Email.EndsWith("@accounts.invalid", StringComparison.OrdinalIgnoreCase)))
            {
                return (StockChannelSelectionStatus.EmailRequired, null);
            }

            if (channel == StockNotificationChannel.Sms)
            {
                var profile = _smsProfiles?.Value.SingleOrDefault();
                if (profile == null || SmsPhoneNormalizer.Normalize(await profile.GetVerifiedPhoneAsync(owner.Id, ct)) == null)
                {
                    return (StockChannelSelectionStatus.VerifiedPhoneRequired, null);
                }
            }

            if (existing == null)
            {
                int count = await _db.BackInStockSubscriptions.AsNoTracking().AsNoCaching()
                    .Where(x => !x.Product.Deleted && x.CustomerId == owner.Id && x.StoreId == storeId)
                    .CountAsync(ct);
                if (count >= catalog.MaximumBackInStockSubscriptions)
                {
                    return (StockChannelSelectionStatus.LimitReached, null);
                }
            }
            else
            {
                // Replace, rather than mutate, the subscription identity. A previously
                // queued delivery cannot target the replacement selection.
                _db.BackInStockSubscriptions.Remove(existing);
            }

            var subscription = new BackInStockSubscription
            {
                CustomerId = owner.Id,
                StoreId = storeId,
                ProductId = product.Id,
                Channel = channel,
                CreatedOnUtc = DateTime.UtcNow
            };
            _db.BackInStockSubscriptions.Add(subscription);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return (StockChannelSelectionStatus.Success, subscription);
        }
        catch (DbUpdateConcurrencyException)
        {
            return (StockChannelSelectionStatus.Conflict, null);
        }
        catch (DbUpdateException ex) when (_db.DataProvider.IsUniquenessViolationException(ex))
        {
            return (StockChannelSelectionStatus.Conflict, null);
        }
    }
}
