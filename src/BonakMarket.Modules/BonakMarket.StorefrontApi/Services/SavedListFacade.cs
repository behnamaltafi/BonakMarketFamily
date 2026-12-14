using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Checkout.ShoppingLists;
using BonakMarket.Core.Data;
using BonakMarket.Core.Security;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Queries;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Adapts Core shopping lists to the storefront catalog and native cart contracts.</summary>
public sealed class SavedListFacade(IShoppingListService lists, StorefrontRequestContext request,
    SmartDbContext db, ProductCatalogMapper products, CartFacade cart, IPermissionService permissions)
{
    /// <summary>Lists private purchase plans.</summary>
    public async Task<PageDto<SavedListSummaryDto>> ListAsync(PageRequest page, CancellationToken ct)
    {
        var result = await lists.ListAsync(request.Customer, request.StoreId, page.Page - 1, page.PageSize, ct);
        return NativePaging.Map(result, result.Select(Map).ToList());
    }

    /// <summary>Loads the list with current catalog information for the visible product references.</summary>
    public async Task<SavedListDetailDto> GetAsync(int id, PageRequest page, CancellationToken ct)
    {
        var detail = await lists.GetAsync(request.Customer, request.StoreId, id, page.Page - 1, page.PageSize, ct);
        var items = await MapItemsAsync(detail.Items.ToList(), ct);
        return new(Map(detail.Summary), NativePaging.Map(detail.Items, items));
    }

    /// <summary>Reads alert preferences without exposing another customer's list.</summary>
    public async Task<SavedListNotificationPreferencesDto> GetNotificationPreferencesAsync(int id, CancellationToken ct) =>
        MapPreferences(await lists.GetNotificationPreferencesAsync(request.Customer, request.StoreId, id, ct));

    /// <summary>Replaces the three opt-in settings for the owned list.</summary>
    public async Task<SavedListNotificationPreferencesDto> SetNotificationPreferencesAsync(int id, SavedListNotificationPreferencesRequest input, CancellationToken ct) =>
        MapPreferences(await lists.SetNotificationPreferencesAsync(request.Customer, request.StoreId, id,
            new(input.BackInStock.Value, input.PriceDrop.Value, input.Discount.Value), ct));

    private static SavedListNotificationPreferencesDto MapPreferences(ShoppingListNotificationPreferences preferences) =>
        new(preferences.BackInStock, preferences.PriceDrop, preferences.Discount);

    /// <summary>Creates a private list.</summary>
    public async Task<SavedListSummaryDto> CreateAsync(SavedListNameRequest input, CancellationToken ct) =>
        Map(await lists.CreateAsync(request.Customer, request.StoreId, input.Name, ct));

    /// <summary>Renames a private list.</summary>
    public async Task<SavedListSummaryDto> RenameAsync(int id, SavedListNameRequest input, CancellationToken ct) =>
        Map(await lists.RenameAsync(request.Customer, request.StoreId, id, input.Name, ct));

    /// <summary>Deletes an owned list and its items.</summary>
    public Task DeleteAsync(int id, CancellationToken ct) =>
        lists.DeleteAsync(request.Customer, request.StoreId, id, ct);

    /// <summary>Sets a saved selection without changing the shopping cart or existing wishlist.</summary>
    public async Task<SavedListItemDto> SetItemAsync(int id, AddCartItem input, CancellationToken ct)
    {
        if (input.Variants?.Any(x => x == null) == true)
            throw new ShoppingListException(ShoppingListError.InvalidSelection);

        var variants = input.Variants?.Select(x => new ShoppingListVariant(x.VariantAttributeId, x.ValueId)).ToArray() ?? [];
        var item = await lists.SetItemAsync(request.Customer, request.StoreId, id, input.ProductId, input.Quantity, variants, ct);
        return (await MapItemsAsync([item], ct))[0];
    }

    /// <summary>Sets the desired quantity of an owned selection.</summary>
    public async Task<SavedListItemDto> UpdateQuantityAsync(int id, int itemId, SavedListQuantityRequest input, CancellationToken ct)
    {
        var item = await lists.UpdateQuantityAsync(request.Customer, request.StoreId, id, itemId, input.Quantity, ct);
        return (await MapItemsAsync([item], ct))[0];
    }

    /// <summary>Deletes an owned selection.</summary>
    public Task DeleteItemAsync(int id, int itemId, CancellationToken ct) =>
        lists.DeleteItemAsync(request.Customer, request.StoreId, id, itemId, ct);


    /// <summary>Copies one owned selection using the same native cart pipeline as a normal add.</summary>
    public async Task<CartChange> CopyItemAsync(int id, int itemId, CancellationToken ct)
    {
        var items = await lists.GetForCartAsync(request.Customer, request.StoreId, id, itemId, ct);
        return await AddToCartAsync(items[0], ct);
    }

    /// <summary>Copies all selections in stable order, stopping at the first rejection.</summary>
    public async Task<SavedListCopyResultDto> CopyAllAsync(int id, CancellationToken ct)
    {
        var items = await lists.GetForCartAsync(request.Customer, request.StoreId, id, null, ct);
        var results = new List<SavedListCopyLineDto>(items.Count);
        bool showWarnings = await cart.CanDisplayPriceAsync();
        bool rejected = false;

        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            if (rejected)
            {
                results.Add(new(item.Id, item.ProductId, "not_attempted", null, []));
                continue;
            }

            var result = await AddToCartAsync(item, ct);
            rejected = result.Status != 200;
            IReadOnlyList<string> warnings = showWarnings && result.Warnings != null ? result.Warnings : [];
            results.Add(new(item.Id, item.ProductId, rejected ? "rejected" : "added", result.Code, warnings));
        }

        // Native cart validation can leave modified tracked entities on a rejection.
        // Do not run any further native writes or read a potentially stale tracked snapshot in this request.
        if (rejected)
        {
            string status = results.Any(x => x.Status == "added") ? "partial" : "rejected";
            return new(status, results, null, true);
        }

        return new(items.Count == 0 ? "empty" : "completed", results, await cart.StateAsync(ct), false);
    }

    private Task<CartChange> AddToCartAsync(ShoppingListItem item, CancellationToken ct) =>
        cart.AddAsync(new AddCartItem
        {
            ProductId = item.ProductId,
            Quantity = item.Quantity,
            Variants = Variants(item)
        }, ct);

    private async Task<List<SavedListItemDto>> MapItemsAsync(IReadOnlyList<ShoppingListItem> items, CancellationToken ct)
    {
        if (items.Count == 0)
            return [];

        var mapped = new Dictionary<int, ProductDto>();
        if (await permissions.AuthorizeAsync(StorefrontPermissions.Catalog, request.Customer))
        {
            var ids = items.Select(x => x.ProductId).Distinct().ToArray();
            var visible = await StorefrontScope.Products(db, request.Customer, request.StoreId, forDetail: true)
                .AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(ct);
            mapped = (await products.MapAsync(visible, true, forListing: false, ct: ct)).ToDictionary(x => x.Id);
        }

        return items.Select(x => new SavedListItemDto(x.Id, x.ProductId, x.Quantity, Variants(x),
            mapped.GetValueOrDefault(x.ProductId), x.CreatedOnUtc, x.UpdatedOnUtc)).ToList();
    }

    private static SavedListSummaryDto Map(ShoppingListSummary summary) =>
        new(summary.Id, summary.Name, summary.ItemCount, summary.CreatedOnUtc, summary.UpdatedOnUtc);

    private static List<VariantChoice> Variants(ShoppingListItem item) =>
        ShoppingListSelection.Decode(item.VariantSelection).Select(x => new VariantChoice
        {
            VariantAttributeId = x.VariantAttributeId,
            ValueId = x.ValueId
        }).ToList();
}
