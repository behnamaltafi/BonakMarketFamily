#nullable enable

using Microsoft.Extensions.Configuration;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Exact audited provider identities and a non-configurable release gate.</summary>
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

    /// <summary>
    /// A source-reviewed per-provider release decision, not an operator setting.
    /// No PSP has passed authoritative evidence and native settlement gates yet.
    /// </summary>
    public static bool IsReleased(string? systemName)
        => false;

    public static bool AnyReleased => IsReleased(PardakhtNovin) || IsReleased(Zarinpal) || IsReleased(Behpardakht);

    /// <summary>Operator switch is additional to, not a bypass of, the release gate.</summary>
    public static bool IsEnabled(IConfiguration? configuration, string? systemName)
        => IsSupported(systemName) && IsReleased(systemName) &&
            configuration?.GetValue<bool>("StorefrontApi:EnableOnlineCheckout") == true;

    public static bool IsValidAmount(decimal amount, string? currencyCode)
        => currencyCode == "IRR" && amount > 0 && amount <= long.MaxValue && amount == decimal.Truncate(amount);
}
