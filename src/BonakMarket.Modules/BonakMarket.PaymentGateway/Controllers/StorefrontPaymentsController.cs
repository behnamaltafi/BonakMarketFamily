using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using BonakMarket.Core.Security;
using BonakMarket.PaymentGateway.Models;
using BonakMarket.PaymentGateway.Services;
using BonakMarket.StorefrontApi;
using BonakMarket.StorefrontApi.Controllers;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.PaymentGateway.Controllers;

/// <summary>Customer payment history and guarded idempotent start contract. No bank calls in this phase.</summary>
[StorefrontPermission(StorefrontPermissions.Orders)]
public sealed class StorefrontPaymentsController(StorefrontRequestContext request, StorefrontPaymentQueries payments)
    : StorefrontController
{
    /// <summary>Lists payment attempts for an owned order; legacy unbound attempts are excluded.</summary>
    [HttpGet("api/storefront/v1/orders/{orderId:int}/payments")]
    [ProducesResponseType(typeof(PageDto<StorefrontPaymentDto>), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 404)]
    public async Task<ActionResult<PageDto<StorefrontPaymentDto>>> List(int orderId, [FromQuery] PageRequest paging,
        CancellationToken ct)
    {
        if (!Request.IsHttps) return Error(400, "https_required");
        if (!HasCustomerScope()) return Error(403, "identity_mismatch");
        if (!await payments.OrderExistsAsync(request.Customer.Id, request.StoreId, orderId, ct))
            return Error(404, "order_not_found");
        return Ok(await payments.ListAsync(request.Customer.Id, request.StoreId, orderId, paging, ct));
    }

    /// <summary>Reads an attempt by its public ID without querying or confirming the bank.</summary>
    [HttpGet("api/storefront/v1/payments/{paymentId:guid}")]
    [ProducesResponseType(typeof(StorefrontPaymentDto), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 404)]
    public async Task<ActionResult<StorefrontPaymentDto>> Get(Guid paymentId, CancellationToken ct)
    {
        if (!Request.IsHttps) return Error(400, "https_required");
        if (!HasCustomerScope()) return Error(403, "identity_mismatch");
        var result = await payments.FindAsync(request.Customer.Id, request.StoreId, paymentId, ct);
        return result == null ? Error(404, "payment_not_found") : Ok(result);
    }

    /// <summary>
    /// Reserves the start API contract. Returns an existing same-key payment if present;
    /// otherwise returns 503 until safe online checkout placement and bank verification are enabled.
    /// </summary>
    [HttpPost("api/storefront/v1/orders/{orderId:int}/payments")]
    [StorefrontPermission(StorefrontPermissions.Checkout)]
    [StorefrontPermission(Permissions.Catalog.DisplayPrice)]
    [ProducesResponseType(typeof(StorefrontPaymentDto), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 400)]
    [ProducesResponseType(typeof(ProblemDetails), 404)]
    [ProducesResponseType(typeof(ProblemDetails), 503)]
    public async Task<ActionResult<StorefrontPaymentDto>> Start(int orderId,
        [FromHeader(Name = "Idempotency-Key")] string key, CancellationToken ct)
    {
        if (!Request.IsHttps) return Error(400, "https_required");
        if (!HasCustomerScope()) return Error(403, "identity_mismatch");
        if (!OfflineCheckoutPolicy.IsValidKey(key)) return Error(400, "invalid_idempotency_key");
        if (!await payments.OrderExistsAsync(request.Customer.Id, request.StoreId, orderId, ct))
            return Error(404, "order_not_found");

        // There is no trusted online order placement snapshot yet. Never infer the
        // order's original currency or accept a customer-supplied payment amount.
        var existing = await payments.FindExistingAsync(request.Customer.Id, request.StoreId, orderId,
            Guid.ParseExact(key, "D"), ct);
        if (existing != null) return Ok(existing);
        return Error(503, "online_payment_unavailable");
    }

    private bool HasCustomerScope()
        => request.Customer != null && request.Customer.Id > 0 && request.StoreId > 0 && !request.IsGuestCart;
}
