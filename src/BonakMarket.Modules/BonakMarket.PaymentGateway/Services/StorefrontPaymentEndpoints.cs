using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>HTTP boundary for the internal payment workflow. Creates a fresh payment scope for each bank operation.</summary>
public sealed class StorefrontPaymentEndpoints(IServiceScopeFactory scopes, IConfiguration configuration)
{
    internal bool CanStart => OnlineCheckoutPolicy.AnyReleased &&
        configuration.GetValue<bool>("StorefrontApi:EnableOnlineCheckout");

    internal async Task<OnlinePaymentStartResult> StartAsync(int customerId, int storeId, int orderId,
        Guid key, CancellationToken ct)
    {
        if (!CanStart)
        {
            return new(OnlinePaymentStartOutcome.ProviderDisabled);
        }

        // Explicit scope boundary: never share the HTTP request's tracked cart/customer entities
        // or deferred SaveChanges with a durable bank intent.
        await using var scope = scopes.CreateAsyncScope();
        var worker = scope.ServiceProvider.GetRequiredService<OnlinePaymentEndpointWorker>();
        return await worker.StartAsync(customerId, storeId, orderId, key, ct);
    }

    internal async Task<OnlinePaymentCallbackOutcome> ObserveAsync(string provider, Guid paymentId, Uri actual,
        IEnumerable<KeyValuePair<string, StringValues>> fields, CancellationToken ct)
    {
        if (!OnlineCheckoutPolicy.IsReleased(provider))
        {
            return OnlinePaymentCallbackOutcome.NotReady;
        }

        await using var scope = scopes.CreateAsyncScope();
        var worker = scope.ServiceProvider.GetRequiredService<OnlinePaymentEndpointWorker>();
        return await worker.ObserveAsync(provider, paymentId, actual, fields, ct);
    }
}
