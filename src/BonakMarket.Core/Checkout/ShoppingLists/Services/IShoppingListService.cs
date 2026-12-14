#nullable enable

using BonakMarket.Collections;
using BonakMarket.Core.Identity;

namespace BonakMarket.Core.Checkout.ShoppingLists;

/// <summary>Manages private, store-scoped customer purchase plans.</summary>
public interface IShoppingListService
{
    /// <summary>Lists the customer's plans, ordered by most recent modification.</summary>
    Task<IPagedList<ShoppingListSummary>> ListAsync(Customer customer, int storeId, int pageIndex, int pageSize, CancellationToken ct = default);
    /// <summary>Loads an owned list and its paginated selections.</summary>
    Task<ShoppingListDetails> GetAsync(Customer customer, int storeId, int listId, int pageIndex, int pageSize, CancellationToken ct = default);
    /// <summary>Reads the alert preferences of an owned list.</summary>
    Task<ShoppingListNotificationPreferences> GetNotificationPreferencesAsync(Customer customer, int storeId, int listId, CancellationToken ct = default);
    /// <summary>Replaces the alert preferences of an owned list.</summary>
    Task<ShoppingListNotificationPreferences> SetNotificationPreferencesAsync(Customer customer, int storeId, int listId,
        ShoppingListNotificationPreferences preferences, CancellationToken ct = default);
    /// <summary>Creates a new, empty list.</summary>
    Task<ShoppingListSummary> CreateAsync(Customer customer, int storeId, string name, CancellationToken ct = default);
    /// <summary>Renames an existing list.</summary>
    Task<ShoppingListSummary> RenameAsync(Customer customer, int storeId, int listId, string name, CancellationToken ct = default);
    /// <summary>Deletes an owned list and its selections.</summary>
    Task DeleteAsync(Customer customer, int storeId, int listId, CancellationToken ct = default);
    /// <summary>Adds a selection or sets its desired quantity if already present.</summary>
    Task<ShoppingListItem> SetItemAsync(Customer customer, int storeId, int listId, int productId, int quantity,
        IReadOnlyList<ShoppingListVariant> variants, CancellationToken ct = default);
    /// <summary>Sets the desired quantity of an existing owned selection.</summary>
    Task<ShoppingListItem> UpdateQuantityAsync(Customer customer, int storeId, int listId, int itemId, int quantity, CancellationToken ct = default);
    /// <summary>Removes an owned selection, including unavailable products.</summary>
    Task DeleteItemAsync(Customer customer, int storeId, int listId, int itemId, CancellationToken ct = default);
    /// <summary>Loads one or all selections for native cart operations; never removes them.</summary>
    Task<IReadOnlyList<ShoppingListItem>> GetForCartAsync(Customer customer, int storeId, int listId, int? itemId, CancellationToken ct = default);
}
