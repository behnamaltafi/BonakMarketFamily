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
public sealed class SavedListsController(SavedListFacade lists) : StorefrontController
{
    /// <summary>Lists private purchase plans with item counts.</summary>
    [HttpGet]
    public async Task<ActionResult<PageDto<SavedListSummaryDto>>> List([FromQuery] PageRequest page, CancellationToken ct) =>
        Ok(await lists.ListAsync(page, ct));

    /// <summary>Reads an owned purchase plan with its paged selections.</summary>
    [HttpGet("{listId:int}")]
    public async Task<ActionResult<SavedListDetailDto>> Get(int listId, [FromQuery] PageRequest page, CancellationToken ct) =>
        Ok(await lists.GetAsync(listId, page, ct));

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
}
