using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using BonakMarket.Core.Security;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Models;
using BonakMarket.PaymentGateway.Services;
using BonakMarket.StorefrontApi;
using BonakMarket.StorefrontApi.Controllers;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.PaymentGateway.Controllers;

/// <summary>Customer payment history and guarded post-placement bank start.</summary>
[StorefrontPermission(StorefrontPermissions.Orders)]
public sealed class StorefrontPaymentsController(StorefrontRequestContext request, StorefrontPaymentQueries payments,
    StorefrontPaymentEndpoints endpoints)
    : StorefrontController
{
    /// <summary>Lists payment attempts for an owned order; legacy unbound attempts are excluded.</summary>
    [HttpGet("api/storefront/v1/orders/{orderId:int}/payments")]
    [ProducesResponseType(typeof(PageDto<StorefrontPaymentDto>), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 404)]
    public async Task<ActionResult<PageDto<StorefrontPaymentDto>>> List(int orderId, [FromQuery] PaymentHistoryRequest paging,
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
    /// Starts a released provider after the owned native order commits, using its original
    /// accepted quote. Same-key recovery never resends an ambiguous bank request.
    /// </summary>
    [HttpPost("api/storefront/v1/orders/{orderId:int}/payments")]
    [StorefrontPermission(StorefrontPermissions.Checkout)]
    [StorefrontPermission(Permissions.Catalog.DisplayPrice)]
    [ProducesResponseType(typeof(StorefrontPaymentDto), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 400)]
    [ProducesResponseType(typeof(ProblemDetails), 404)]
    [ProducesResponseType(typeof(ProblemDetails), 409)]
    [ProducesResponseType(typeof(ProblemDetails), 503)]
    public async Task<ActionResult<StorefrontPaymentDto>> Start(int orderId,
        [FromHeader(Name = "Idempotency-Key")] string key, CancellationToken ct)
    {
        if (!Request.IsHttps) return Error(400, "https_required");
        if (!HasCustomerScope()) return Error(403, "identity_mismatch");
        if (!OfflineCheckoutPolicy.IsValidKey(key)) return Error(400, "invalid_idempotency_key");
        if (!await payments.OrderExistsAsync(request.Customer.Id, request.StoreId, orderId, ct))
            return Error(404, "order_not_found");

        var parsedKey = Guid.ParseExact(key, "D");
        var existing = await payments.FindExistingAsync(request.Customer.Id, request.StoreId, orderId, parsedKey, ct);
        if (existing != null && (existing.Status != "created" || !endpoints.CanStart)) return Ok(existing);
        if (!endpoints.CanStart) return Error(503, "online_payment_unavailable");

        try
        {
            var result = await endpoints.StartAsync(request.Customer.Id, request.StoreId, orderId, parsedKey, ct);
            switch (result.Outcome)
            {
                case OnlinePaymentStartOutcome.IdempotencyConflict:
                    return Error(409, "idempotency_conflict");
                case OnlinePaymentStartOutcome.ReservationConflict:
                    return Error(409, "payment_reservation_conflict");
                case OnlinePaymentStartOutcome.OrderNotPayable:
                    return Error(409, "order_not_payable");
                case OnlinePaymentStartOutcome.NotConfigured:
                case OnlinePaymentStartOutcome.ProviderDisabled:
                    return Error(503, "online_payment_unavailable");
            }

            if (!result.PaymentId.HasValue) return Error(503, "payment_start_requires_reconciliation");
            var persisted = await payments.FindAsync(request.Customer.Id, request.StoreId, result.PaymentId.Value, ct);
            if (persisted == null || persisted.OrderId != orderId ||
                (result.Outcome == OnlinePaymentStartOutcome.RequiresReconciliation && persisted.Status == "awaiting_payment"))
                return Error(503, "payment_start_requires_reconciliation");

            // Only the first successful committed start gets a browser handoff; history,
            // GET status, and repeated start requests contain no gateway token.
            return Ok(OnlinePaymentHandoffProjection.Attach(persisted, result));
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // A lost response/commit is never a reason to create a new key or retry a bank call.
            // Never expose or log raw PSP response, callback fields, or credentials.
            return Error(503, "payment_start_requires_reconciliation");
        }
    }

    private bool HasCustomerScope()
        => request.Customer != null && request.Customer.Id > 0 && request.StoreId > 0 && !request.IsGuestCart;
}
