using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Common.Services;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.Behpardakht;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.PaymentGateway.Providers;

/// <summary>Native discovery excludes online gateways outside released, configured storefront checkout.</summary>
public sealed class PaymentGatewayAvailabilityFilter(IConfiguration configuration,
    StorefrontRequestContext storefront, ICurrencyService currencies,
    PardakhtNovinConfigurationService pna, ZarinpalConfigurationService zarinpal,
    BehpardakhtConfigurationService behpardakht) : IPaymentMethodFilter
{
    public async Task<bool> IsExcludedAsync(PaymentFilterRequest request)
    {
        var systemName = request.PaymentProvider?.Metadata.SystemName;
        if (!OnlineCheckoutPolicy.IsSupported(systemName))
        {
            return false;
        }

        if (!OnlineCheckoutPolicy.IsEnabled(configuration, systemName) || storefront?.Customer == null ||
            storefront.IsGuestCart || storefront.StoreId != request.StoreId || request.StoreId <= 0 ||
            request.Cart == null || currencies.PrimaryCurrency?.CurrencyCode != "IRR")
        {
            return true;
        }

        var credentialStore = systemName switch
        {
            PardakhtNovinProvider.SystemName => pna.CredentialStore,
            ZarinpalProvider.SystemName => zarinpal.CredentialStore,
            _ => behpardakht.CredentialStore
        };

        try
        {
            var state = await credentialStore.ReadAsync(request.StoreId, CancellationToken.None);
            return !credentialStore.IsConfigured(state, request.StoreId) ||
                await credentialStore.HasOtherStoreConfigurationAsync(request.StoreId, CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }
}
