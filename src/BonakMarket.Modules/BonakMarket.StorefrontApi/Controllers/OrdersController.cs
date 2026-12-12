using Microsoft.AspNetCore.Mvc;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Security;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Queries;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.StorefrontApi.Controllers;

[Route("api/storefront/v1/orders")]
[StorefrontPermission(StorefrontPermissions.Orders)]
public sealed class OrdersController(OrderQueries orders, IOrderProcessingService processing, ISettingFactory settings,
    StorefrontRequestContext request, IPaymentService payments, IPermissionService permissions, ILocalizationService localization = null) : StorefrontController
{
    private string InvoiceUrl(int id) => Url.Action("Print", "Order", new { id, pdf = true, area = "" });

    private string PaymentUrl(int id) => Url.Action("Details", "Order", new { id, area = "" });

    [HttpGet]
    public async Task<ActionResult<PageDto<OrderDto>>> Get([FromQuery] OrderSearchRequest filter, CancellationToken ct) =>
        Ok(await orders.ListAsync(filter, ct));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<OrderDetailDto>> Get(int id, [FromServices] OrderCancellationService cancellation, CancellationToken ct)
    {
        var order = await orders.DetailAsync(id, ct);
        if (order == null) return Error(404, "order_not_found");
        var entity = await orders.FindOwnedAsync(id, ct);
        if (entity == null) return Error(404, "order_not_found");
        var canReorder = (await settings.LoadSettingsAsync<OrderSettings>(request.StoreId)).IsReOrderAllowed &&
            await permissions.AuthorizeAsync(StorefrontPermissions.Cart, request.Customer) &&
            await permissions.AuthorizeAsync(Permissions.Cart.AccessShoppingCart, request.Customer);
        var canReturn = processing.CanReturnItems(entity) &&
            await permissions.AuthorizeAsync(StorefrontPermissions.Returns, request.Customer);
        var canRetry = await payments.CanRePostProcessPaymentAsync(entity);
        return Ok(order with
        {
            AllowedActions = new(canReorder, await cancellation.CanCancelAsync(entity, ct), canReturn, canRetry, false, true),
            BrowserInvoiceUrl = InvoiceUrl(id),
            BrowserPaymentUrl = canRetry ? PaymentUrl(id) : null
        });
    }

    /// <summary>Read-only native order/payment status. This endpoint never verifies or captures a gateway payment.</summary>
    [HttpGet("{id:int}/payment-status")]
    public async Task<ActionResult<OrderPaymentStatusDto>> PaymentStatus(int id, CancellationToken ct)
    {
        var order = await orders.FindOwnedAsync(id, ct);
        if (order == null) return Error(404, "order_not_found");
        var canRetry = await payments.CanRePostProcessPaymentAsync(order);
        var display = OrderCurrencyDisplay.Create(order.CustomerCurrencyCode, order.CurrencyRate);
        return Ok(new OrderPaymentStatusDto(order.Id, OrderStatusMapping.Order(order.OrderStatusId, localization),
            OrderStatusMapping.Payment(order.PaymentStatusId, localization), order.PaymentStatus == BonakMarket.Core.Checkout.Payment.PaymentStatus.Paid,
            order.PaidDateUtc, order.UpdatedOnUtc, display.Amount(order.OrderTotal), display.Amount(order.RefundedAmount),
            order.CustomerCurrencyCode, order.CurrencyRate, canRetry, true,
            canRetry ? PaymentUrl(id) : null));
    }

    [HttpGet("{id:int}/browser-actions")]
    public async Task<ActionResult<OrderBrowserActionsDto>> BrowserActions(int id, CancellationToken ct)
    {
        var order = await orders.FindOwnedAsync(id, ct);
        if (order == null) return Error(404, "order_not_found");
        return Ok(new OrderBrowserActionsDto(InvoiceUrl(id),
            PaymentUrl(id), await payments.CanRePostProcessPaymentAsync(order), true));
    }

    /// <summary>Cancels an eligible owned order using the native lifecycle. Does not refund payments.</summary>
    [HttpPost("{id:int}/cancel")]
    [ProducesResponseType(typeof(OrderCancellationDto), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 404)]
    [ProducesResponseType(typeof(ProblemDetails), 409)]
    [ProducesResponseType(typeof(ProblemDetails), 503)]
    public async Task<ActionResult<OrderCancellationDto>> Cancel(int id, [FromServices] OrderCancellationService cancellation, CancellationToken ct)
    {
        var result = await cancellation.CancelAsync(id, ct);
        return result switch
        {
            OrderCancellationResult.Cancelled => Ok(new OrderCancellationDto(id,
                OrderStatusMapping.Order((int)OrderStatus.Cancelled, localization))),
            OrderCancellationResult.NotFound => Error(404, "order_not_found"),
            OrderCancellationResult.NotAllowed => Error(409, "order_cancellation_not_allowed"),
            _ => Error(503, "order_cancellation_unavailable")
        };
    }

    [HttpPost("{id:int}/reorder")]
    [StorefrontPermission(StorefrontPermissions.Cart)]
    [StorefrontPermission(Permissions.Cart.AccessShoppingCart)]
    [ProducesResponseType(typeof(CartStateDto), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 404)]
    [ProducesResponseType(typeof(ProblemDetails), 403)]
    public async Task<ActionResult<CartStateDto>> ReOrder(int id, [FromServices] CartFacade cart, CancellationToken ct)
    {
        var order = await orders.FindOwnedAsync(id, ct);
        if (order == null) return Error(404, "order_not_found");
        if (!(await settings.LoadSettingsAsync<OrderSettings>(request.StoreId)).IsReOrderAllowed)
            return Error(403, "reorder_not_allowed");
        var before = await cart.ItemsAsync();
        await processing.ReOrderAsync(order);
        var state = await cart.StateAsync(ct);
        // Native reorder can skip invalid items and does not return per-item warnings.
        // Report an observed shortage only; do not claim that every variant was copied.
        if (ReorderCartDelta.HasShortage(order.OrderItems, before, state.Items))
            state = state with { Warnings = state.Warnings.Append("reorder_quantity_incomplete").Distinct().ToArray() };
        return Ok(state);
    }
}
