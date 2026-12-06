using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Engine.Modularity;
using BonakMarket.Http;
using Microsoft.Extensions.Configuration;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.PaymentGateway.Providers;

namespace BonakMarket.PaymentGateway.Providers.Zarinpal;

/// <summary>Native provider identity and configuration entry point. Live REST processing is not implemented yet.</summary>
[SystemName("Payments.Zarinpal")]
[FriendlyName("Zarinpal")]
[Order(110)]
[PaymentMethod(PaymentMethodType.Redirection)]
public sealed class ZarinpalProvider(CheckoutPlacementEvidenceStore evidence = null, IConfiguration configuration = null,
    StorefrontRequestContext storefront = null)
    : OnlinePaymentProviderBase(SystemName, evidence, configuration, storefront), IConfigurable
{
    internal const string SystemName = OnlineCheckoutPolicy.Zarinpal;

    public RouteInfo GetConfigurationRoute()
        => new("Configure", "PaymentGatewayAdmin", new { area = "Admin", provider = "zarinpal" });

}
