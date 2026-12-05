using System.Threading.Tasks;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Widgets;
using BonakMarket.Engine.Modularity;
using BonakMarket.Http;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>Native provider identity for the PNA REST integration under development.</summary>
[SystemName("Payments.PardakhtNovin")]
[FriendlyName("Pardakht Novin Arian")]
[Order(100)]
[PaymentMethod(PaymentMethodType.Redirection)]
public sealed class PardakhtNovinProvider : PaymentMethodBase, IConfigurable
{
    internal const string SystemName = "Payments.PardakhtNovin";

    public RouteInfo GetConfigurationRoute()
        => new("Configure", "PaymentGatewayAdmin", new { area = "Admin", provider = "pna" });

    public override bool DisplayInPaymentMethodList => false;

    public override Widget GetPaymentInfoWidget() => null;

    // Fail closed even if an administrator enables this provider in native settings
    // or a caller bypasses the payment method filter.
    public override Task<PreProcessPaymentResult> PreProcessPaymentAsync(ProcessPaymentRequest request)
        => throw Unavailable();

    public override Task<ProcessPaymentResult> ProcessPaymentAsync(ProcessPaymentRequest request)
        => throw Unavailable();

    public override Task PostProcessPaymentAsync(PostProcessPaymentRequest request)
        => throw Unavailable();

    private static PaymentException Unavailable()
        => new("Pardakht Novin is not available for checkout yet.", SystemName);
}
