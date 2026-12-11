#nullable enable
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Common;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Persists the latest checkout attempt and reserves its accepted quote evidence before native order placement.</summary>
public sealed class CheckoutAttemptStore(SmartDbContext db, StorefrontRequestContext request,
    CheckoutPlacementEvidenceStore placementEvidence)
{
    private const string AttemptKey = "BonakMarket.Storefront.OrderAttempt.v1";

    private IQueryable<GenericAttribute> AttemptRows() => db.GenericAttributes.Where(x =>
        x.EntityId == request.Customer.Id && x.KeyGroup == request.Customer.GenericAttributes.EntityName &&
        x.StoreId == request.StoreId && x.Key == AttemptKey);

    internal async Task<CheckoutAttempt?> ReadAsync(CancellationToken ct)
    {
        var value = await AttemptRows().AsNoTracking().Select(x => x.Value).SingleOrDefaultAsync(ct);
        return value == null ? null : JsonSerializer.Deserialize<CheckoutAttempt>(value)
            ?? throw new InvalidOperationException("Invalid checkout attempt.");
    }

    internal Task<bool> OrderExistsAsync(Guid id, CancellationToken ct) => db.Orders.IgnoreQueryFilters().AsNoTracking()
        .AnyAsync(x => x.OrderGuid == id, ct);

    internal async Task<bool> RequiresReconciliationAsync(CheckoutAttempt? attempt, CancellationToken ct)
        => attempt?.Status == "started" && !await OrderExistsAsync(attempt.SessionId, ct);

    internal async Task<bool> TryReserveAsync(CheckoutAttempt attempt, CheckoutDraft draft, CheckoutReviewDto quote, CancellationToken ct)
    {
        Guid id = attempt.SessionId;
        // Serializable reservation also protects across processes when the installed distributed lock is local.
        await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            var row = await AttemptRows().SingleOrDefaultAsync(ct);
            var latest = row == null ? null : JsonSerializer.Deserialize<CheckoutAttempt>(row.Value);
            if (latest != null && (latest.SessionId == id ||
                await RequiresReconciliationAsync(latest, ct)))
                return false;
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
                request.StoreId, draft.Payment!.SystemName, quote.PayableTotal,
                quote.CurrencyCode, DateTime.UtcNow), ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        return true;
    }

    internal Task<int> MarkRejectedAsync(CheckoutAttempt attempt, CheckoutAttempt rejected, CancellationToken ct)
    {
        // Update only the attempt row, never flush tracked entities from a rolled-back placement.
        return AttemptRows().Where(x => x.Value == JsonSerializer.Serialize(attempt))
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.Value, JsonSerializer.Serialize(rejected)), ct);
    }
}
