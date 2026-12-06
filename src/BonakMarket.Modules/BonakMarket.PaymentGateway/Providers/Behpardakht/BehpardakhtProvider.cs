using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Engine.Modularity;
using BonakMarket.Http;
using Microsoft.Extensions.Configuration;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.PaymentGateway.Providers;

namespace BonakMarket.PaymentGateway.Providers.Behpardakht;

/// <summary>Native provider identity and configuration entry point. Live SOAP processing is not implemented yet.</summary>
[SystemName("Payments.Behpardakht")]
[FriendlyName("Behpardakht")]
[Order(120)]
[PaymentMethod(PaymentMethodType.Redirection)]
public sealed class BehpardakhtProvider(CheckoutPlacementEvidenceStore evidence = null, IConfiguration configuration = null,
    StorefrontRequestContext storefront = null)
    : OnlinePaymentProviderBase(SystemName, evidence, configuration, storefront), IConfigurable
{
    internal const string SystemName = OnlineCheckoutPolicy.Behpardakht;

    public RouteInfo GetConfigurationRoute()
        => new("Configure", "PaymentGatewayAdmin", new { area = "Admin", provider = "behpardakht" });

}
