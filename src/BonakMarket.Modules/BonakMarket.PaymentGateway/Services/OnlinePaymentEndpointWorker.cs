using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;
using BonakMarket.Core.Data;
using BonakMarket.Core.Stores;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Runs each external payment operation in a clean, independent unit of work.</summary>
internal sealed class OnlinePaymentEndpointWorker(SmartDbContext db, IConfiguration configuration,
    OnlinePaymentPlacementResolver placement, OnlinePaymentLifecycle lifecycle)
{
    internal async Task<OnlinePaymentStartResult> StartAsync(int customerId, int storeId, int orderId,
        Guid key, CancellationToken ct)
    {
        if (!OnlineCheckoutPolicy.AnyReleased || !configuration.GetValue<bool>("StorefrontApi:EnableOnlineCheckout") ||
            db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer")
        {
            return new(OnlinePaymentStartOutcome.ProviderDisabled);
        }

        var snapshot = await placement.ResolveAsync(customerId, storeId, orderId, key, ct);
        if (snapshot == null)
        {
            return new(OnlinePaymentStartOutcome.OrderNotPayable);
        }
        if (!OnlineCheckoutPolicy.IsEnabled(configuration, snapshot.ProviderSystemName))
        {
            return new(OnlinePaymentStartOutcome.ProviderDisabled);
        }

        var result = await lifecycle.StartAsync(snapshot, ct);
        if (result.Handoff != null)
        {
            // Recheck the committed native order once more before the HTTP response leaves
            // this scope. Native concurrent writers still require release-stage verification.
            var current = await placement.ResolveAsync(customerId, storeId, orderId, key, ct);
            if (current != snapshot)
            {
                return result with { Outcome = OnlinePaymentStartOutcome.RequiresReconciliation, Handoff = null };
            }
        }

        return result;
    }

    internal async Task<OnlinePaymentCallbackOutcome> ObserveAsync(string provider, Guid paymentId, Uri actual,
        IEnumerable<KeyValuePair<string, StringValues>> fields, CancellationToken ct)
    {
        // Do not consult the operator enable switch here: a released provider may have an
        // outstanding payment even after new starts are disabled. The release gate is mandatory.
        if (!OnlineCheckoutPolicy.IsReleased(provider) || !OnlineCheckoutPolicy.IsSupported(provider) ||
            paymentId == Guid.Empty || db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer")
        {
            return OnlinePaymentCallbackOutcome.NotReady;
        }

        int? storeId = await db.Set<PaymentAttempt>().AsNoTracking()
            .Where(x => x.PublicId == paymentId && x.ProviderSystemName == provider)
            .Select(x => (int?)x.StoreId).SingleOrDefaultAsync(ct);
        if (!storeId.HasValue)
        {
            return OnlinePaymentCallbackOutcome.InvalidCorrelation;
        }

        var store = await db.Set<Store>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == storeId.Value, ct);
        if (store == null || !OnlinePaymentCallbackOrigin.Matches(store.GetBaseUri(), paymentId, provider, actual))
        {
            return OnlinePaymentCallbackOutcome.InvalidCorrelation;
        }

        return await lifecycle.ObserveCallbackAsync(provider, storeId.Value, paymentId, fields, ct);
    }
}
