using System.Threading.Tasks;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Widgets;
using BonakMarket.Engine.Modularity;
using BonakMarket.Http;

namespace BonakMarket.PaymentGateway.Providers.Zarinpal;

/// <summary>Native provider identity and configuration entry point. Live REST processing is not implemented yet.</summary>
[SystemName("Payments.Zarinpal")]
[FriendlyName("Zarinpal")]
[Order(110)]
[PaymentMethod(PaymentMethodType.Redirection)]
public sealed class ZarinpalProvider : PaymentMethodBase, IConfigurable
{
    internal const string SystemName = "Payments.Zarinpal";

    public RouteInfo GetConfigurationRoute()
        => new("Configure", "PaymentGatewayAdmin", new { area = "Admin", provider = "zarinpal" });

    public override bool DisplayInPaymentMethodList => false;
    public override Widget GetPaymentInfoWidget() => null;

    public override Task<PreProcessPaymentResult> PreProcessPaymentAsync(ProcessPaymentRequest request)
        => throw Unavailable();

    public override Task<ProcessPaymentResult> ProcessPaymentAsync(ProcessPaymentRequest request)
        => throw Unavailable();

    public override Task PostProcessPaymentAsync(PostProcessPaymentRequest request)
        => throw Unavailable();

    private static PaymentException Unavailable()
        => new("Zarinpal is not available for checkout yet.", SystemName);
}
