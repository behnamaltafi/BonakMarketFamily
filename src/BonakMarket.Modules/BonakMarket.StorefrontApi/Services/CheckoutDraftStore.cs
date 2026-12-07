#nullable enable
using System.Text.Json;
using BonakMarket.Core.Common;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.Threading;

namespace BonakMarket.StorefrontApi.Services;

public sealed class CheckoutDraftStore(SmartDbContext db, StorefrontRequestContext request, IDistributedLockProvider locks, GuestCartSqlLock sqlLock)
{
    private const string DraftKey = "BonakMarket.Storefront.CheckoutDraft.v1";

    internal CheckoutDraft? Read()
    {
        var value = request.Customer.GenericAttributes.Get<string>(DraftKey, request.StoreId);
        if (string.IsNullOrEmpty(value)) return null;
        try { return JsonSerializer.Deserialize<CheckoutDraft>(value); }
        catch (JsonException) { return null; }
    }

    internal async Task SaveAsync(CheckoutDraft draft, CancellationToken ct)
    {
        request.Customer.GenericAttributes.Set(DraftKey, JsonSerializer.Serialize(draft), request.StoreId);
        await db.SaveChangesAsync(ct);
    }

    internal async Task<IAsyncDisposable> AcquireAsync(CancellationToken ct)
    {
        var key = $"storefront.checkout-draft:{request.StoreId}:{request.Customer.Id}";
        // Reuse the existing SQL session lock for multi-replica checkout writes.
        // The native distributed lock remains the fallback for other providers.
        if (sqlLock.Supported)
            return await sqlLock.AcquireAsync(key, ct);

        return await locks.GetLock(key).AcquireAsync(TimeSpan.FromSeconds(10), ct);
    }

    internal async Task ClearAsync(CancellationToken ct)
    {
        request.Customer.GenericAttributes.Set<string>(DraftKey, null, request.StoreId);
        await db.SaveChangesAsync(ct);
    }
}
