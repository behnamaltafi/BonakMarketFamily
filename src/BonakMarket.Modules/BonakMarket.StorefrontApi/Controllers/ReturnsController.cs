using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Data;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Messaging;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Queries;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.StorefrontApi.Controllers;

[Route("api/storefront/v1")]
[StorefrontPermission(StorefrontPermissions.Returns)]
[StorefrontPermission(StorefrontPermissions.Orders)]
public sealed class ReturnsController(SmartDbContext db, StorefrontRequestContext request, IOrderProcessingService processing,
    OrderSettings settings, LocalizationSettings localization, IMessageFactory messages, ILocalizationService statusLocalization = null, ILogger<ReturnsController> logger = null) : StorefrontController
{
    private IQueryable<ReturnCase> Owned() => StorefrontScope.Returns(db, request.Customer, request.StoreId);
    private IQueryable<Order> Orders() => StorefrontScope.Orders(db, request.Customer, request.StoreId);
    private IQueryable<OrderItem> OwnedItems()
    {
        var orders = Orders();
        return db.OrderItems.AsNoTracking().Where(x => orders.Any(o => o.Id == x.OrderId));
    }

    private IQueryable<ReturnCaseDto> Project(IQueryable<ReturnCase> query)
    {
        var items = OwnedItems();
        // Keep existing owned cases even if their original item was removed.
        return from x in query
               join item in items on x.OrderItemId equals item.Id into ownedItems
               from item in ownedItems.DefaultIfEmpty()
               select new ReturnCaseDto(x.Id, x.OrderItemId, x.Quantity, x.ReasonForReturn, x.RequestedAction,
                   x.CustomerComments, x.ReturnCaseStatusId, x.CreatedOnUtc)
               {
                   OrderId = item == null ? null : item.OrderId,
                   ProductId = item == null ? null : item.ProductId
               };
    }

    private ReturnCaseDto Localize(ReturnCaseDto item) =>
        item with { Status = OrderStatusMapping.Return(item.StatusId, statusLocalization) };

    [HttpGet("returns")]
    public async Task<ActionResult<PageDto<ReturnCaseDto>>> List([FromQuery] ReturnSearchRequest page, CancellationToken ct)
    {
        var query = CommerceListQueries.FilterReturns(Owned().AsNoTracking(), page);
        if (page.OrderId.HasValue || page.ProductId.HasValue)
        {
            var items = OwnedItems();
            if (page.OrderId.HasValue) items = items.Where(x => x.OrderId == page.OrderId.Value);
            if (page.ProductId.HasValue) items = items.Where(x => x.ProductId == page.ProductId.Value);
            query = query.Where(x => items.Any(i => i.Id == x.OrderItemId));
        }
        var projected = Project(query);
        var ordered = page.Sort == DateSort.Oldest
            ? projected.OrderBy(x => x.CreatedOnUtc).ThenBy(x => x.Id)
            : projected.OrderByDescending(x => x.CreatedOnUtc).ThenByDescending(x => x.Id);
        var result = await ordered.PageAsync(page, ct);
        return Ok(result with { Items = result.Items.Select(Localize).ToArray() });
    }

    [HttpGet("returns/{id:int}")]
    public async Task<ActionResult<ReturnCaseDto>> Get(int id, CancellationToken ct)
    {
        var result = await Project(Owned().AsNoTracking().Where(x => x.Id == id)).FirstOrDefaultAsync(ct);
        return result == null ? Error(404, "return_not_found") : Ok(Localize(result));
    }

    private (string[] Reasons, string[] Actions) Choices(Order order)
    {
        string reasons = settings.GetLocalizedSetting(x => x.ReturnRequestReasons, order.CustomerLanguageId, order.StoreId, true, false);
        string actions = settings.GetLocalizedSetting(x => x.ReturnRequestActions, order.CustomerLanguageId, order.StoreId, true, false);
        return (string.IsNullOrWhiteSpace(reasons) ? [] : JsonSerializer.Deserialize<string[]>(reasons) ?? [],
            string.IsNullOrWhiteSpace(actions) ? [] : JsonSerializer.Deserialize<string[]>(actions) ?? []);
    }

    private async Task<List<ReturnableItemDto>> Quantities(Order order, CancellationToken ct)
    {
        var ids = order.OrderItems.Select(x => x.Id).ToArray();
        var existing = await db.ReturnCases.AsNoTracking().Where(x => ids.Contains(x.OrderItemId))
            .GroupBy(x => x.OrderItemId).Select(x => new { Id = x.Key, Quantity = x.Sum(y => y.Quantity) })
            .ToDictionaryAsync(x => x.Id, x => x.Quantity, ct);
        return order.OrderItems.Select(x => new ReturnableItemDto(x.Id, x.ProductId,
            Math.Max(0, x.Quantity - existing.GetValueOrDefault(x.Id)))).ToList();
    }

    [HttpGet("orders/{id:int}/return-options")]
    public async Task<ActionResult<ReturnOptionsDto>> Options(int id, CancellationToken ct)
    {
        var order = await Orders().Include(x => x.OrderItems).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (order == null) return Error(404, "order_not_found");
        var choices = Choices(order);
        var allowed = processing.CanReturnItems(order);
        return Ok(new ReturnOptionsDto(allowed, choices.Reasons, choices.Actions,
            allowed ? await Quantities(order, ct) : []));
    }

    [HttpPost("orders/{id:int}/returns")]
    [ProducesResponseType(typeof(ReturnCreatedDto), 201)]
    public async Task<ActionResult<ReturnCreatedDto>> Create(int id, [FromBody] ReturnRequest input, CancellationToken ct)
    {
        if (input.Items == null || input.Items.Count == 0 || input.Items.Any(x => x == null || x.Quantity < 1) ||
            input.Items.Select(x => x.OrderItemId).Distinct().Count() != input.Items.Count)
            return Error(400, "invalid_return_items");
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var order = await Orders().Include(x => x.OrderItems).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (order == null) return Error(404, "order_not_found");
        if (!processing.CanReturnItems(order)) return Error(403, "returns_not_allowed");
        var choices = Choices(order);
        if (!choices.Reasons.Contains(input.Reason) || !choices.Actions.Contains(input.Action))
            return Error(422, "invalid_return_reason_or_action");
        var quantities = (await Quantities(order, ct)).ToDictionary(x => x.OrderItemId, x => x.MaxQuantity);
        if (input.Items.Any(x => !quantities.TryGetValue(x.OrderItemId, out var max) || x.Quantity > max))
            return Error(422, "return_quantity_exceeded");
        var cases = input.Items.Select(x => new ReturnCase
        {
            Kind = ReturnCaseKind.Return, StoreId = order.StoreId, CustomerId = request.Customer.Id,
            OrderItemId = x.OrderItemId, Quantity = x.Quantity, ReasonForReturn = input.Reason,
            RequestedAction = input.Action, CustomerComments = input.Comments, StaffNotes = string.Empty,
            ReturnCaseStatus = ReturnCaseStatus.Pending, CreatedOnUtc = DateTime.UtcNow, UpdatedOnUtc = DateTime.UtcNow
        }).ToList();
        db.ReturnCases.AddRange(cases);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        // The return is already committed. A notification failure is not a failed return
        // and must not encourage the client to submit the same quantity again.
        var warnings = await NotifyStoreOwnerAsync(order, cases);
        var created = cases.Select(x => Localize(new ReturnCaseDto(x.Id, x.OrderItemId, x.Quantity,
            x.ReasonForReturn, x.RequestedAction, x.CustomerComments, x.ReturnCaseStatusId, x.CreatedOnUtc)
        {
            OrderId = order.Id,
            ProductId = order.OrderItems.First(i => i.Id == x.OrderItemId).ProductId
        })).ToArray();
        return StatusCode(201, new ReturnCreatedDto(order.Id, created.Select(x => x.Id).ToArray(), created) { Warnings = warnings });
    }

    private async Task<List<string>> NotifyStoreOwnerAsync(Order order, List<ReturnCase> cases)
    {
        var warnings = new List<string>();
        foreach (var item in cases)
        {
            try
            {
                await messages.SendNewReturnCaseStoreOwnerNotificationAsync(item,
                    order.OrderItems.First(x => x.Id == item.OrderItemId), localization.DefaultAdminLanguageId);
            }
            catch (Exception ex)
            {
                logger?.LogWarning("Return {ReturnId} notification failed: {ErrorType}", item.Id, ex.GetType().Name);
                if (warnings.Count == 0) warnings.Add("return_notification_failed");
            }
        }
        return warnings;
    }
}
