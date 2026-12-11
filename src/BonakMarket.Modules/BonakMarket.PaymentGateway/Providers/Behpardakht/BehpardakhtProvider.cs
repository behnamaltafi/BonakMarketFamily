using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Engine.Modularity;
using BonakMarket.Http;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.PaymentGateway.Providers;

namespace BonakMarket.PaymentGateway.Providers.Behpardakht;

/// <summary>Native provider identity and configuration entry point. Live SOAP processing is not implemented yet.</summary>
[SystemName("Payments.Behpardakht")]
[FriendlyName("Behpardakht")]
[Order(120)]
[PaymentMethod(PaymentMethodType.Redirection)]
public sealed class BehpardakhtProvider(CheckoutPlacementEvidenceStore evidence = null,
    StorefrontRequestContext storefront = null)
    : OnlinePaymentProviderBase(SystemName, evidence, storefront), IConfigurable
{
    internal const string SystemName = OnlineCheckoutPolicy.Behpardakht;

    public RouteInfo GetConfigurationRoute()
        => new("Configure", "PaymentGatewayAdmin", new { area = "Admin", provider = "behpardakht" });

}
