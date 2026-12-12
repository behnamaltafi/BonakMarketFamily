using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Primitives;
using BonakMarket.Core.Data;
using BonakMarket.Core.Stores;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Runs each external payment operation in a clean, independent unit of work.</summary>
internal sealed class OnlinePaymentEndpointWorker(SmartDbContext db,
    OnlinePaymentPlacementResolver placement, OnlinePaymentLifecycle lifecycle,
    OnlinePaymentSettlementService settlement)
{
    internal async Task<OnlinePaymentStartResult> StartAsync(int customerId, int storeId, int orderId,
        Guid key, CancellationToken ct)
    {
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer")
        {
            return new(OnlinePaymentStartOutcome.ProviderDisabled);
        }

        var snapshot = await placement.ResolveAsync(customerId, storeId, orderId, key, ct);
        if (snapshot == null)
        {
            return new(OnlinePaymentStartOutcome.OrderNotPayable);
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
        // Disabling new payments must not prevent correlation of outstanding bank attempts.
        if (!OnlineCheckoutPolicy.IsSupported(provider) ||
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

        var outcome = await lifecycle.ObserveCallbackAsync(provider, storeId.Value, paymentId, fields, ct);
        if (outcome != OnlinePaymentCallbackOutcome.AlreadyVerified)
        {
            // A provisional confirmation is not proof of final money movement.
            return outcome;
        }

        // The correlated attempt has persisted verification evidence, either just recorded or replayed.
        // Settlement rechecks the exact order, amount, store and evidence under its own
        // transaction and atomically stages the payment-applied outbox message.
        var applied = await settlement.ApplyAsync(storeId.Value, paymentId, provider, ct);
        return applied is OnlinePaymentSettlementOutcome.Applied or OnlinePaymentSettlementOutcome.AlreadyApplied
            ? OnlinePaymentCallbackOutcome.AlreadyVerified
            : OnlinePaymentCallbackOutcome.RequiresReconciliation;
    }
}
