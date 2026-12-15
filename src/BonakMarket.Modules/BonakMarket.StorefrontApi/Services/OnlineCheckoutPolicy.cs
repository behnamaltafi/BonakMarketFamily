#nullable enable
using BonakMarket.Core.Common;
using BonakMarket.Core.Checkout.Payment;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Exact audited provider identities and online payment amount requirements.</summary>
public static class OnlineCheckoutPolicy
{
    public const string PardakhtNovin = ManagedOnlinePaymentMethods.PardakhtNovin;
    public const string Zarinpal = ManagedOnlinePaymentMethods.Zarinpal;
    public const string Behpardakht = ManagedOnlinePaymentMethods.Behpardakht;
    public const string ModuleName = "BonakMarket.PaymentGateway";

    public static bool IsSupported(string? systemName)
        => ManagedOnlinePaymentMethods.Contains(systemName);

    public static bool IsSupported(string? systemName, string? implementation, string? moduleName)
        => moduleName == ModuleName && ((systemName, implementation) switch
        {
            (PardakhtNovin, "BonakMarket.PaymentGateway.Providers.PardakhtNovin.PardakhtNovinProvider") => true,
            (Zarinpal, "BonakMarket.PaymentGateway.Providers.Zarinpal.ZarinpalProvider") => true,
            (Behpardakht, "BonakMarket.PaymentGateway.Providers.Behpardakht.BehpardakhtProvider") => true,
            _ => false
        });

    public static bool IsValidAmount(decimal amount, string? currencyCode)
        => RialPaymentAmount.IsValid(amount, currencyCode);
}
