using System.Data;
using BonakMarket.Collections;
using BonakMarket.Core.Catalog.Attributes;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Security;
using BonakMarket.Core.Stores;

namespace BonakMarket.Core.Checkout.ShoppingLists;

/// <inheritdoc/>
public sealed class ShoppingListService(IDbContextFactory<SmartDbContext> factory, IPermissionService permissions,
    IAclService acl, IStoreMappingService storeMappings) : IShoppingListService
{
    /// <inheritdoc/>
    public async Task<IPagedList<ShoppingListSummary>> ListAsync(Customer customer, int storeId, int pageIndex,
        int pageSize, CancellationToken ct = default)
    {
        await AuthorizeAsync(customer, storeId);
        ValidatePage(pageIndex, pageSize);
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = Summaries(db, Owned(db, customer, storeId).AsNoTracking()
            .OrderByDescending(x => x.UpdatedOnUtc).ThenByDescending(x => x.Id));
        return await LoadPageAsync(query, pageIndex, pageSize, ct);
    }

    /// <inheritdoc/>
    public async Task<ShoppingListDetails> GetAsync(Customer customer, int storeId, int listId, int pageIndex,
        int pageSize, CancellationToken ct = default)
    {
        await AuthorizeAsync(customer, storeId);
        ValidatePage(pageIndex, pageSize);
        await using var db = await factory.CreateDbContextAsync(ct);
        var owned = Owned(db, customer, storeId).AsNoTracking().Where(x => x.Id == listId);
        var summary = await Summaries(db, owned).SingleOrDefaultAsync(ct) ?? throw Missing();
        var query = db.ShoppingListItems.AsNoTracking().Where(x => owned.Any(l => l.Id == x.ShoppingListId))
            .OrderBy(x => x.Id);
        var items = await LoadPageAsync(query, pageIndex, pageSize, ct);
        return new(summary, items);
    }

    /// <inheritdoc/>
    public async Task<ShoppingListNotificationPreferences> GetNotificationPreferencesAsync(Customer customer, int storeId,
        int listId, CancellationToken ct = default)
    {
        await AuthorizeAsync(customer, storeId);
        await using var db = await factory.CreateDbContextAsync(ct);
        return await Owned(db, customer, storeId).AsNoTracking()
            .Where(x => x.Id == listId)
            .Select(x => new ShoppingListNotificationPreferences(x.NotifyBackInStock, x.NotifyPriceDrop, x.NotifyDiscount))
            .SingleOrDefaultAsync(ct) ?? throw Missing();
    }

    /// <inheritdoc/>
    public Task<ShoppingListNotificationPreferences> SetNotificationPreferencesAsync(Customer customer, int storeId, int listId,
        ShoppingListNotificationPreferences preferences, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        return WriteAsync(customer, storeId, async db =>
        {
            var list = await FindOwnedAsync(db, customer, storeId, listId, ct);
            if (list.NotifyBackInStock != preferences.BackInStock ||
                list.NotifyPriceDrop != preferences.PriceDrop || list.NotifyDiscount != preferences.Discount)
            {
                // Reset only the changed preference baselines, even if disabled and re-enabled
                // between scheduled observations. The same transaction owns preference and baseline changes.
                bool resetStock = list.NotifyBackInStock != preferences.BackInStock;
                bool resetPrice = list.NotifyPriceDrop != preferences.PriceDrop;
                bool resetDiscount = list.NotifyDiscount != preferences.Discount;
                var observations = db.ShoppingListObservations.Where(x =>
                    db.ShoppingListItems.Any(i => i.Id == x.ShoppingListItemId && i.ShoppingListId == list.Id));
                var revision = Guid.NewGuid();
                var due = DateTime.UtcNow;
                await observations.ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Available, x => resetStock ? (bool?)null : x.Available)
                    .SetProperty(x => x.UnitPrice, x => resetPrice ? (decimal?)null : x.UnitPrice)
                    .SetProperty(x => x.Discounted, x => resetDiscount ? (bool?)null : x.Discounted)
                    .SetProperty(x => x.Revision, revision)
                    .SetProperty(x => x.NextCheckUtc, due), ct);

                list.NotifyBackInStock = preferences.BackInStock;
                list.NotifyPriceDrop = preferences.PriceDrop;
                list.NotifyDiscount = preferences.Discount;
                list.UpdatedOnUtc = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
            }

            return preferences;
        }, ct);
    }

    /// <inheritdoc/>
    public Task<ShoppingListSummary> CreateAsync(Customer customer, int storeId, string name, CancellationToken ct = default)
    {
        name = ShoppingListSelection.NormalizeName(name);
        string key = ShoppingListSelection.NameKey(name);
        return WriteAsync(customer, storeId, async db =>
        {
            if (!await db.Stores.AnyAsync(x => x.Id == storeId, ct))
                throw new ShoppingListException(ShoppingListError.AccessDenied);
            var owned = Owned(db, customer, storeId);
            if (await owned.AnyAsync(x => x.NameKey == key, ct))
                throw new ShoppingListException(ShoppingListError.DuplicateName);
            if (await owned.CountAsync(ct) >= ShoppingListLimits.MaxLists)
                throw new ShoppingListException(ShoppingListError.ListLimitReached);

            var now = DateTime.UtcNow;
            var list = new ShoppingList
            {
                CustomerId = customer.Id, StoreId = storeId, Name = name, NameKey = key,
                CreatedOnUtc = now, UpdatedOnUtc = now
            };
            db.ShoppingLists.Add(list);
            await db.SaveChangesAsync(ct);
            return Summary(list, 0);
        }, ct);
    }

    /// <inheritdoc/>
    public Task<ShoppingListSummary> RenameAsync(Customer customer, int storeId, int listId, string name, CancellationToken ct = default)
    {
        name = ShoppingListSelection.NormalizeName(name);
        string key = ShoppingListSelection.NameKey(name);
        return WriteAsync(customer, storeId, async db =>
        {
            var list = await FindOwnedAsync(db, customer, storeId, listId, ct);
            if (await Owned(db, customer, storeId).AnyAsync(x => x.Id != listId && x.NameKey == key, ct))
                throw new ShoppingListException(ShoppingListError.DuplicateName);
            list.Name = name;
            list.NameKey = key;
            list.UpdatedOnUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return Summary(list, await Items(db, list).CountAsync(ct));
        }, ct);
    }

    /// <inheritdoc/>
    public async Task DeleteAsync(Customer customer, int storeId, int listId, CancellationToken ct = default)
    {
        await WriteAsync(customer, storeId, async db =>
        {
            var list = await FindOwnedAsync(db, customer, storeId, listId, ct);
            db.ShoppingLists.Remove(list);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    /// <inheritdoc/>
    public Task<ShoppingListItem> SetItemAsync(Customer customer, int storeId, int listId, int productId, int quantity,
        IReadOnlyList<ShoppingListVariant> variants, CancellationToken ct = default)
    {
        ValidateQuantity(quantity);
        string selection = ShoppingListSelection.Encode(variants);
        string key = ShoppingListSelection.Fingerprint(selection);
        return WriteAsync(customer, storeId, async db =>
        {
            var list = await FindOwnedAsync(db, customer, storeId, listId, ct);
            await ValidateProductAsync(db, customer, storeId, productId, ShoppingListSelection.Decode(selection), ct);
            var items = Items(db, list);
            var item = await items.SingleOrDefaultAsync(x => x.ProductId == productId && x.SelectionKey == key, ct);
            var now = DateTime.UtcNow;
            if (item == null)
            {
                if (await items.CountAsync(ct) >= ShoppingListLimits.MaxItems)
                    throw new ShoppingListException(ShoppingListError.ItemLimitReached);
                item = new ShoppingListItem
                {
                    ShoppingListId = list.Id, ProductId = productId, VariantSelection = selection,
                    SelectionKey = key, CreatedOnUtc = now
                };
                db.ShoppingListItems.Add(item);
            }
            if (item.Id > 0 && item.Quantity != quantity)
            {
                await db.ShoppingListObservations.Where(x => x.ShoppingListItemId == item.Id).ExecuteDeleteAsync(ct);
            }
            item.Quantity = quantity;
            item.UpdatedOnUtc = now;
            list.UpdatedOnUtc = now;
            await db.SaveChangesAsync(ct);
            return item;
        }, ct);
    }

    /// <inheritdoc/>
    public Task<ShoppingListItem> UpdateQuantityAsync(Customer customer, int storeId, int listId, int itemId,
        int quantity, CancellationToken ct = default)
    {
        ValidateQuantity(quantity);
        return WriteAsync(customer, storeId, async db =>
        {
            var list = await FindOwnedAsync(db, customer, storeId, listId, ct);
            var item = await FindItemAsync(db, list, itemId, ct);
            if (item.Id > 0 && item.Quantity != quantity)
            {
                await db.ShoppingListObservations.Where(x => x.ShoppingListItemId == item.Id).ExecuteDeleteAsync(ct);
            }
            item.Quantity = quantity;
            item.UpdatedOnUtc = DateTime.UtcNow;
            list.UpdatedOnUtc = item.UpdatedOnUtc;
            await db.SaveChangesAsync(ct);
            return item;
        }, ct);
    }

    /// <inheritdoc/>
    public async Task DeleteItemAsync(Customer customer, int storeId, int listId, int itemId, CancellationToken ct = default)
    {
        await WriteAsync(customer, storeId, async db =>
        {
            var list = await FindOwnedAsync(db, customer, storeId, listId, ct);
            db.ShoppingListItems.Remove(await FindItemAsync(db, list, itemId, ct));
            list.UpdatedOnUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<ShoppingListItem>> GetForCartAsync(Customer customer, int storeId, int listId,
        int? itemId, CancellationToken ct = default)
    {
        await AuthorizeAsync(customer, storeId);
        if (!await permissions.AuthorizeAsync(Permissions.Cart.AccessShoppingCart, customer))
            throw new ShoppingListException(ShoppingListError.AccessDenied);
        await using var db = await factory.CreateDbContextAsync(ct);
        var owned = Owned(db, customer, storeId).AsNoTracking().Where(x => x.Id == listId);
        if (!await owned.AnyAsync(ct))
            throw Missing();
        var query = db.ShoppingListItems.AsNoTracking().Where(x => owned.Any(l => l.Id == x.ShoppingListId));
        if (itemId.HasValue)
            query = query.Where(x => x.Id == itemId.Value);
        var items = await query.OrderBy(x => x.Id).Take(ShoppingListLimits.MaxItems + 1).ToListAsync(ct);
        if (itemId.HasValue && items.Count == 0)
            throw Missing();
        if (items.Count > ShoppingListLimits.MaxItems)
            throw new ShoppingListException(ShoppingListError.ItemLimitReached);
        return items;
    }

    private async Task<T> WriteAsync<T>(Customer customer, int storeId, Func<SmartDbContext, Task<T>> write, CancellationToken ct)
    {
        await AuthorizeAsync(customer, storeId);
        await using var db = await factory.CreateDbContextAsync(ct);
        // Keep owner/name and per-list cardinality checks in the same serializable transaction as the write.
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            T result = await write(db);
            await tx.CommitAsync(ct);
            return result;
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ShoppingListException(ShoppingListError.Conflict);
        }
        catch (DbUpdateException ex) when (db.DataProvider.IsUniquenessViolationException(ex))
        {
            throw new ShoppingListException(ShoppingListError.Conflict);
        }
    }

    private async Task AuthorizeAsync(Customer customer, int storeId)
    {
        if (customer == null || customer.Id <= 0 || storeId <= 0 || !customer.Active || customer.Deleted ||
            !customer.IsRegistered() || !await permissions.AuthorizeAsync(Permissions.Cart.AccessWishlist, customer))
            throw new ShoppingListException(ShoppingListError.AccessDenied);
    }

    private static IQueryable<ShoppingList> Owned(SmartDbContext db, Customer customer, int storeId) =>
        db.ShoppingLists.Where(x => x.CustomerId == customer.Id && x.StoreId == storeId);

    private static IQueryable<ShoppingListSummary> Summaries(SmartDbContext db, IQueryable<ShoppingList> query) =>
        query.Select(x => new ShoppingListSummary(x.Id, x.Name,
            db.ShoppingListItems.Count(i => i.ShoppingListId == x.Id), x.CreatedOnUtc, x.UpdatedOnUtc));

    private static ShoppingListSummary Summary(ShoppingList list, int count) =>
        new(list.Id, list.Name, count, list.CreatedOnUtc, list.UpdatedOnUtc);

    private static IQueryable<ShoppingListItem> Items(SmartDbContext db, ShoppingList list) =>
        db.ShoppingListItems.Where(x => x.ShoppingListId == list.Id);

    private static async Task<ShoppingList> FindOwnedAsync(SmartDbContext db, Customer customer, int storeId, int id, CancellationToken ct) =>
        await Owned(db, customer, storeId).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Missing();

    private static async Task<ShoppingListItem> FindItemAsync(SmartDbContext db, ShoppingList list, int id, CancellationToken ct) =>
        await Items(db, list).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Missing();

    private static ShoppingListException Missing() => new(ShoppingListError.NotFound);

    private static void ValidateQuantity(int quantity)
    {
        if (quantity < 1 || quantity > ShoppingListLimits.MaxQuantity)
            throw new ShoppingListException(ShoppingListError.InvalidQuantity);
    }

    private static async Task<IPagedList<T>> LoadPageAsync<T>(IQueryable<T> query, int pageIndex, int pageSize, CancellationToken ct)
    {
        var page = await query.ToPagedList(pageIndex, pageSize).LoadAsync(cancelToken: ct);
        // Detach the returned pageable from the factory context, which is disposed after this operation.
        return page.ToList().ToPagedList(pageIndex, pageSize, page.TotalCount);
    }

    private static void ValidatePage(int pageIndex, int pageSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pageIndex);
        if (pageIndex >= ShoppingListLimits.MaxPageNumber)
            throw new ArgumentOutOfRangeException(nameof(pageIndex));
        if (pageSize < 1 || pageSize > ShoppingListLimits.MaxPageSize)
            throw new ArgumentOutOfRangeException(nameof(pageSize));
    }

    private async Task ValidateProductAsync(SmartDbContext db, Customer customer, int storeId, int productId,
        IReadOnlyList<ShoppingListVariant> variants, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var product = await db.Products.AsNoTracking().ApplyStandardFilter()
            .Where(x => x.Id == productId && !x.Deleted && !x.DisableWishlistButton &&
                (x.Visibility == ProductVisibility.Full || x.Visibility == ProductVisibility.SearchResults ||
                    x.Visibility == ProductVisibility.ProductPage) &&
                (x.AvailableStartDateTimeUtc == null || x.AvailableStartDateTimeUtc <= now) &&
                (x.AvailableEndDateTimeUtc == null || x.AvailableEndDateTimeUtc >= now))
            .Include(x => x.ProductVariantAttributes).ThenInclude(x => x.ProductVariantAttributeValues)
            .SingleOrDefaultAsync(ct);
        if (product == null ||
            (product.LimitedToStores && !(await storeMappings.GetAuthorizedStoreIdsAsync(nameof(Product), productId)).Contains(storeId)) ||
            (product.SubjectToAcl && !(await acl.GetAuthorizedCustomerRoleIdsAsync(nameof(Product), productId))
                .Intersect(customer.CustomerRoleMappings.Where(x => x.CustomerRole?.Active == true).Select(x => x.CustomerRoleId)).Any()))
            throw new ShoppingListException(ShoppingListError.ProductUnavailable);

        // A plan may contain an unconfigured product. The native cart validates required choices,
        // combinations, sellability and quantity at copy time, not when a plan is saved.
        foreach (var group in variants.GroupBy(x => x.VariantAttributeId))
        {
            var attribute = product.ProductVariantAttributes.FirstOrDefault(x => x.Id == group.Key);
            if (attribute == null || !attribute.IsListTypeAttribute() ||
                (!attribute.IsMultipleChoice && group.Count() > 1) ||
                group.Any(x => !attribute.ProductVariantAttributeValues.Any(v => v.Id == x.ValueId)))
                throw new ShoppingListException(ShoppingListError.InvalidSelection);
        }
    }
}
