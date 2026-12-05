using System.Threading.Tasks;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Widgets;
using BonakMarket.Engine.Modularity;
using BonakMarket.Http;

namespace BonakMarket.PaymentGateway.Providers.Behpardakht;

/// <summary>Native provider identity and configuration entry point. Live SOAP processing is not implemented yet.</summary>
[SystemName("Payments.Behpardakht")]
[FriendlyName("Behpardakht")]
[Order(120)]
[PaymentMethod(PaymentMethodType.Redirection)]
public sealed class BehpardakhtProvider : PaymentMethodBase, IConfigurable
{
    internal const string SystemName = "Payments.Behpardakht";

    public RouteInfo GetConfigurationRoute()
        => new("Configure", "PaymentGatewayAdmin", new { area = "Admin", provider = "behpardakht" });

    public override bool DisplayInPaymentMethodList => false;
    public override Widget GetPaymentInfoWidget() => null;

    public override Task<PreProcessPaymentResult> PreProcessPaymentAsync(ProcessPaymentRequest request)
        => throw Unavailable();

    public override Task<ProcessPaymentResult> ProcessPaymentAsync(ProcessPaymentRequest request)
        => throw Unavailable();

    public override Task PostProcessPaymentAsync(PostProcessPaymentRequest request)
        => throw Unavailable();

    private static PaymentException Unavailable()
        => new("Behpardakht is not available for checkout yet.", SystemName);
}
