using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Primitives;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Internal provider dispatch, never selects a payment method from untrusted input.
/// No public checkout or callback controller is connected until activation gates pass.</summary>
internal sealed class OnlinePaymentLifecycle(
    OnlinePaymentCoordinator<string, string> pna,
    OnlinePaymentCoordinator<string, ZarinpalCallbackInput> zarinpal,
    OnlinePaymentCoordinator<BehpardakhtCredentials, BehpardakhtCallbackInput> behpardakht)
{
    internal Task<OnlinePaymentStartResult> StartAsync(OnlinePaymentSnapshot snapshot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return snapshot.ProviderSystemName switch
        {
            PardakhtNovinProvider.SystemName => pna.StartAsync(snapshot, ct),
            ZarinpalProvider.SystemName => zarinpal.StartAsync(snapshot, ct),
            BehpardakhtProvider.SystemName => behpardakht.StartAsync(snapshot, ct),
            _ => throw new ArgumentException("Unsupported payment provider.", nameof(snapshot))
        };
    }

    internal Task<OnlinePaymentCallbackOutcome> ObserveCallbackAsync(string providerSystemName, int trustedStoreId,
        Guid paymentId, IEnumerable<KeyValuePair<string, StringValues>> fields, CancellationToken ct)
    {
        // The HTTP entry point must resolve the store from its trusted origin and choose
        // exactly one documented form/query transport. The coordinator independently checks
        // provider/store/public payment ID and the original stored authority.
        if (trustedStoreId <= 0 || paymentId == Guid.Empty)
        {
            return Task.FromResult(OnlinePaymentCallbackOutcome.InvalidCorrelation);
        }

        switch (providerSystemName)
        {
            case PardakhtNovinProvider.SystemName:
                if (PardakhtNovinCallbackInput.TryReadToken(fields, out string token))
                {
                    return pna.ConfirmCallbackAsync(trustedStoreId, paymentId, token, ct);
                }
                break;
            case ZarinpalProvider.SystemName:
                if (ZarinpalCallbackInput.TryParse(fields, out var zp))
                {
                    return zarinpal.ConfirmCallbackAsync(trustedStoreId, paymentId, zp, ct);
                }
                break;
            case BehpardakhtProvider.SystemName:
                if (BehpardakhtCallbackInput.TryParse(fields, out var bp))
                {
                    return behpardakht.ConfirmCallbackAsync(trustedStoreId, paymentId, bp, ct);
                }
                break;
        }

        return Task.FromResult(OnlinePaymentCallbackOutcome.InvalidCorrelation);
    }
}
