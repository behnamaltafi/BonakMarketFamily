using Microsoft.AspNetCore.Mvc;
using BonakMarket.Core.Security;
using BonakMarket.StorefrontApi.Filters;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.StorefrontApi.Controllers;

/// <summary>Customer-owned named shopping lists. The existing wishlist API remains independent.</summary>
[Route("api/storefront/v1/saved-lists")]
[StorefrontPermission(StorefrontPermissions.Wishlist)]
[StorefrontPermission(Permissions.Cart.AccessWishlist)]
[SavedListExceptionFilter]
public sealed class SavedListsController(SavedListFacade lists, CartFacade cart) : StorefrontController
{
    /// <summary>Lists private purchase plans with item counts.</summary>
    [HttpGet]
    public async Task<ActionResult<PageDto<SavedListSummaryDto>>> List([FromQuery] PageRequest page, CancellationToken ct) =>
        Ok(await lists.ListAsync(page, ct));

    /// <summary>Reads an owned purchase plan with its paged selections.</summary>
    [HttpGet("{listId:int}")]
    public async Task<ActionResult<SavedListDetailDto>> Get(int listId, [FromQuery] PageRequest page, CancellationToken ct) =>
        Ok(await lists.GetAsync(listId, page, ct));

    /// <summary>Reads the current alert preferences of an owned list.</summary>
    [HttpGet("{listId:int}/notifications")]
    public async Task<ActionResult<SavedListNotificationPreferencesDto>> GetNotificationPreferences(int listId, CancellationToken ct) =>
        Ok(await lists.GetNotificationPreferencesAsync(listId, ct));

    /// <summary>Replaces all alert preferences of an owned list.</summary>
    [HttpPut("{listId:int}/notifications")]
    public async Task<ActionResult<SavedListNotificationPreferencesDto>> SetNotificationPreferences(int listId,
        [FromBody] SavedListNotificationPreferencesRequest input, CancellationToken ct) =>
        Ok(await lists.SetNotificationPreferencesAsync(listId, input, ct));

    /// <summary>Creates an empty, private purchase plan.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(SavedListSummaryDto), 201)]
    public async Task<ActionResult<SavedListSummaryDto>> Create([FromBody] SavedListNameRequest input, CancellationToken ct)
    {
        var list = await lists.CreateAsync(input, ct);
        return CreatedAtAction(nameof(Get), new { listId = list.Id }, list);
    }

    /// <summary>Renames an owned list.</summary>
    [HttpPut("{listId:int}")]
    public async Task<ActionResult<SavedListSummaryDto>> Rename(int listId, [FromBody] SavedListNameRequest input, CancellationToken ct) =>
        Ok(await lists.RenameAsync(listId, input, ct));

    /// <summary>Deletes an owned list and its selections, without changing cart or wishlist.</summary>
    [HttpDelete("{listId:int}")]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Delete(int listId, CancellationToken ct)
    {
        await lists.DeleteAsync(listId, ct);
        return NoContent();
    }

    /// <summary>Adds a selection or sets its quantity if it already exists in this list.</summary>
    [HttpPost("{listId:int}/items")]
    [StorefrontPermission(StorefrontPermissions.Catalog)]
    public async Task<ActionResult<SavedListItemDto>> SetItem(int listId, [FromBody] AddCartItem input, CancellationToken ct) =>
        Ok(await lists.SetItemAsync(listId, input, ct));

    /// <summary>Changes the desired quantity of an owned selection.</summary>
    [HttpPut("{listId:int}/items/{itemId:int}")]
    public async Task<ActionResult<SavedListItemDto>> UpdateQuantity(int listId, int itemId, [FromBody] SavedListQuantityRequest input, CancellationToken ct) =>
        Ok(await lists.UpdateQuantityAsync(listId, itemId, input, ct));

    /// <summary>Removes an owned selection, including unavailable products.</summary>
    [HttpDelete("{listId:int}/items/{itemId:int}")]
    [ProducesResponseType(204)]
    public async Task<IActionResult> DeleteItem(int listId, int itemId, CancellationToken ct)
    {
        await lists.DeleteItemAsync(listId, itemId, ct);
        return NoContent();
    }

    /// <summary>Copies a single owned selection into the native shopping cart without removing it from the list.</summary>
    [HttpPost("{listId:int}/items/{itemId:int}/cart")]
    [StorefrontPermission(StorefrontPermissions.Cart)]
    [StorefrontPermission(Permissions.Cart.AccessShoppingCart)]
    public async Task<ActionResult<CartStateDto>> CopyItem(int listId, int itemId, CancellationToken ct)
    {
        var result = await lists.CopyItemAsync(listId, itemId, ct);
        if (result.Status != 200)
            return await CartProblemResponse.FailureAsync(result, cart);
        return Ok(await cart.StateAsync(ct, result.Warnings));
    }

    /// <summary>Copies an entire list. Each successful addition is committed natively; a rejection stops the operation.</summary>
    [HttpPost("{listId:int}/cart")]
    [StorefrontPermission(StorefrontPermissions.Cart)]
    [StorefrontPermission(Permissions.Cart.AccessShoppingCart)]
    public async Task<ActionResult<SavedListCopyResultDto>> CopyAll(int listId, CancellationToken ct) =>
        Ok(await lists.CopyAllAsync(listId, ct));
}
