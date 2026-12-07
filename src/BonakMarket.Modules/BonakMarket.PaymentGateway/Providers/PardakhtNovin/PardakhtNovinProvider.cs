using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Engine.Modularity;
using BonakMarket.Http;
using Microsoft.Extensions.Configuration;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.PaymentGateway.Providers;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>Native provider identity for the PNA REST integration under development.</summary>
[SystemName("Payments.PardakhtNovin")]
[FriendlyName("Pardakht Novin Arian")]
[Order(100)]
[PaymentMethod(PaymentMethodType.Redirection)]
public sealed class PardakhtNovinProvider(CheckoutPlacementEvidenceStore evidence = null, IConfiguration configuration = null,
    StorefrontRequestContext storefront = null)
    : OnlinePaymentProviderBase(SystemName, evidence, configuration, storefront), IConfigurable
{
    internal const string SystemName = OnlineCheckoutPolicy.PardakhtNovin;

    public RouteInfo GetConfigurationRoute()
        => new("Configure", "PaymentGatewayAdmin", new { area = "Admin", provider = "pna" });

}
