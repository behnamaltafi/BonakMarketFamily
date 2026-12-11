#nullable enable

using Microsoft.Extensions.Configuration;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Exact audited provider identities and the global online checkout switch.</summary>
public static class OnlineCheckoutPolicy
{
    public const string PardakhtNovin = "Payments.PardakhtNovin";
    public const string Zarinpal = "Payments.Zarinpal";
    public const string Behpardakht = "Payments.Behpardakht";
    public const string ModuleName = "BonakMarket.PaymentGateway";

    public static bool IsSupported(string? systemName)
        => systemName is PardakhtNovin or Zarinpal or Behpardakht;

    public static bool IsSupported(string? systemName, string? implementation, string? moduleName)
        => moduleName == ModuleName && ((systemName, implementation) switch
        {
            (PardakhtNovin, "BonakMarket.PaymentGateway.Providers.PardakhtNovin.PardakhtNovinProvider") => true,
            (Zarinpal, "BonakMarket.PaymentGateway.Providers.Zarinpal.ZarinpalProvider") => true,
            (Behpardakht, "BonakMarket.PaymentGateway.Providers.Behpardakht.BehpardakhtProvider") => true,
            _ => false
        });

    /// <summary>Global kill switch for new online checkout and payment starts; off by default.</summary>
    public static bool IsOnlineCheckoutEnabled(IConfiguration? configuration)
        => configuration?.GetValue<bool>("StorefrontApi:EnableOnlineCheckout") == true;

    /// <summary>Checks the supported provider identity and global switch; native activation is checked separately.</summary>
    public static bool IsEnabled(IConfiguration? configuration, string? systemName)
        => IsSupported(systemName) && IsOnlineCheckoutEnabled(configuration);

    public static bool IsValidAmount(decimal amount, string? currencyCode)
        => currencyCode == "IRR" && amount > 0 && amount <= long.MaxValue && amount == decimal.Truncate(amount);
}
