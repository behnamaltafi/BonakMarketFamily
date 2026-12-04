using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using BonakMarket.Core.Common;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>
/// Preserves accepted quote evidence using native generic attributes, without changing
/// the existing latest-attempt reservation or introducing a second checkout engine.
/// </summary>
public sealed class CheckoutPlacementEvidenceStore(SmartDbContext db)
{
    private const string Prefix = "BonakMarket.Storefront.PlacementEvidence.v1.";

    private IQueryable<GenericAttribute> Rows(int customerId, int storeId, Guid orderGuid)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(customerId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        if (orderGuid == Guid.Empty)
        {
            throw new ArgumentException("Order identity is required.", nameof(orderGuid));
        }

        string key = Prefix + orderGuid.ToString("N");
        return db.GenericAttributes.Where(x => x.EntityId == customerId &&
            x.KeyGroup == nameof(Customer) && x.StoreId == storeId && x.Key == key);
    }

    /// <summary>
    /// Stage evidence within the existing checkout reservation transaction. The caller
    /// saves the reservation and evidence together before invoking native placement.
    /// </summary>
    internal async Task StageAsync(CheckoutPlacementEvidence evidence, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if (db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable ||
            !IsValid(evidence))
        {
            throw new InvalidOperationException("Checkout evidence requires valid data and the native serializable reservation.");
        }

        if (await Rows(evidence.CustomerId, evidence.StoreId, evidence.OrderGuid).AnyAsync(ct))
        {
            throw new InvalidOperationException("Checkout placement evidence already exists.");
        }

        db.GenericAttributes.Add(new GenericAttribute
        {
            EntityId = evidence.CustomerId,
            KeyGroup = nameof(Customer),
            StoreId = evidence.StoreId,
            Key = Prefix + evidence.OrderGuid.ToString("N"),
            Value = JsonSerializer.Serialize(evidence)
        });
    }

    /// <summary>
    /// Reads exact scoped evidence without using a cached attribute or current currency.
    /// Missing, duplicate, malformed and mismatched records never authorize payment.
    /// </summary>
    public async Task<CheckoutPlacementEvidence> ReadAsync(int customerId, int storeId, Guid orderGuid, CancellationToken ct)
    {
        var values = await Rows(customerId, storeId, orderGuid).AsNoTracking()
            .Select(x => x.Value).Take(2).ToListAsync(ct);
        if (values.Count != 1)
        {
            return null;
        }

        try
        {
            var evidence = JsonSerializer.Deserialize<CheckoutPlacementEvidence>(values[0]);
            return IsValid(evidence) && evidence.CustomerId == customerId &&
                evidence.StoreId == storeId && evidence.OrderGuid == orderGuid ? evidence : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsValid(CheckoutPlacementEvidence evidence)
        => evidence != null && evidence.OrderGuid != Guid.Empty &&
            evidence.CustomerId > 0 && evidence.StoreId > 0 &&
            !string.IsNullOrWhiteSpace(evidence.PaymentMethodSystemName) &&
            evidence.PaymentMethodSystemName.Length <= 128 &&
            evidence.AcceptedTotal >= 0 && !string.IsNullOrWhiteSpace(evidence.BaseCurrencyCode) &&
            evidence.BaseCurrencyCode.Length <= 5 && evidence.AcceptedOnUtc.Kind == DateTimeKind.Utc;
}
