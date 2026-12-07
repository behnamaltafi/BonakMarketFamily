using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Common;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Stores;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Persists checkout attempts and delegates confirmed order placement to the native order processor.</summary>
public sealed class CheckoutConfirmationService(SmartDbContext db, StorefrontRequestContext request,
    IOrderProcessingService processing, IStoreContext stores, CheckoutPlacementEvidenceStore placementEvidence,
    CheckoutDeliveryService deliveryScheduling)
{
    private const string AttemptKey = "BonakMarket.Storefront.OrderAttempt.v1";

    /// <summary>Gets or sets the native contextual logger.</summary>
    public ILogger Logger { get; set; } = NullLogger.Instance;

    internal Task<bool> IsMinimumOrderPlacementIntervalValidAsync() =>
        processing.IsMinimumOrderPlacementIntervalValidAsync(request.Customer, stores.CurrentStore);

    internal Task<bool> OwnedOrderExistsAsync(Guid id, CancellationToken ct) =>
        StorefrontScope.Orders(db, request.Customer, request.StoreId).AnyAsync(x => x.OrderGuid == id, ct);

    /// <summary>
    /// Reserves an already validated attempt and delegates placement to the native service.
    /// Returns null if a competing or unresolved attempt prevents reservation.
    /// The caller must hold the existing checkout draft mutation lock.
    /// </summary>
    internal async Task<CheckoutConfirmationDto> TryPlaceAsync(CheckoutAttempt attempt, CheckoutDraft draft,
        CheckoutReviewDto quote, decimal acceptedPrimaryTotal, CancellationToken ct)
    {
        Guid id = attempt.SessionId;
        // Serializable reservation also protects across processes when the installed distributed lock is local.
        await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            var row = await AttemptRows().SingleOrDefaultAsync(ct);
            var latest = row == null ? null : JsonSerializer.Deserialize<CheckoutAttempt>(row.Value);
            if (latest != null && (latest.SessionId == id ||
                latest.Status == "started" && !await OrderExistsAsync(latest.SessionId, ct)))
                return null;
            if (row == null)
            {
                row = new GenericAttribute { EntityId = request.Customer.Id, KeyGroup = request.Customer.GenericAttributes.EntityName,
                    StoreId = request.StoreId, Key = AttemptKey, Value = JsonSerializer.Serialize(attempt) };
                db.GenericAttributes.Add(row);
            }
            else row.Value = JsonSerializer.Serialize(attempt);
            // Preserve the accepted native quote under its own order GUID. The latest
            // attempt may be replaced by a later checkout; its evidence must not be.
            await placementEvidence.StageAsync(new CheckoutPlacementEvidence(id, request.Customer.Id,
                request.StoreId, draft.Payment.SystemName, quote.PayableTotal,
                quote.CurrencyCode, DateTime.UtcNow), ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        // From here the server must finish or preserve the durable uncertain state. Client cancellation is not a retry signal.
        var payment = new ProcessPaymentRequest { CustomerId = request.Customer.Id, StoreId = request.StoreId,
            OrderGuid = id, PaymentMethodSystemName = draft.Payment.SystemName,
            ExpectedOrderTotal = acceptedPrimaryTotal, ExpectedOrderCurrencyCode = quote.CurrencyCode,
            DeliveryReservationId = draft.DeliveryReservationId,
            DeliveryReservationVersion = draft.DeliveryReservationVersion };
        try
        {
            var result = await processing.PlaceOrderAsync(payment, CancellationToken.None);
            if (!result.Success && result.PlacedOrder == null && !await OrderExistsAsync(id, CancellationToken.None))
            {
                var rejected = attempt with { Status = "rejected" };
                // Update only the attempt row, never flush tracked entities from a rolled-back placement.
                await AttemptRows().Where(x => x.Value == JsonSerializer.Serialize(attempt))
                    .ExecuteUpdateAsync(x => x.SetProperty(y => y.Value, JsonSerializer.Serialize(rejected)), CancellationToken.None);
                await deliveryScheduling.ReleaseAsync(draft, CancellationToken.None);
                return await GetConfirmationStateAsync(id, rejected, CancellationToken.None);
            }
        }
        catch (Exception)
        {
            // Preserve the reservation. A failure after native commit can still have produced an order.
            // Never automatically invoke PlaceOrder again. No payment/request data in the log.
            Logger.LogWarning("Native checkout attempt {SessionId} requires outcome reconciliation.", id);
        }
        return await GetConfirmationStateAsync(id, attempt, CancellationToken.None);
    }

    private IQueryable<GenericAttribute> AttemptRows() => db.GenericAttributes.Where(x =>
        x.EntityId == request.Customer.Id && x.KeyGroup == request.Customer.GenericAttributes.EntityName &&
        x.StoreId == request.StoreId && x.Key == AttemptKey);

    internal async Task<CheckoutAttempt> ReadAttemptAsync(CancellationToken ct)
    {
        var value = await AttemptRows().AsNoTracking().Select(x => x.Value).SingleOrDefaultAsync(ct);
        return value == null ? null : JsonSerializer.Deserialize<CheckoutAttempt>(value)
            ?? throw new InvalidOperationException("Invalid checkout attempt.");
    }

    internal Task<bool> OrderExistsAsync(Guid id, CancellationToken ct) => db.Orders.IgnoreQueryFilters().AsNoTracking()
        .AnyAsync(x => x.OrderGuid == id, ct);

    internal async Task<CheckoutConfirmationDto> GetConfirmationStateAsync(Guid id, CheckoutAttempt attempt, CancellationToken ct)
    {
        var order = await StorefrontScope.Orders(db, request.Customer, request.StoreId).AsNoTracking()
            .FirstOrDefaultAsync(x => x.OrderGuid == id, ct);
        if (order != null) return new(id, "placed", order.Id, order.OrderNumber, OrderStatusMapping.Payment(order.PaymentStatusId), false);
        var rejected = attempt?.Status == "rejected";
        return new(id, rejected ? "rejected" : "requiresReconciliation", null, null, null, !rejected);
    }
}
