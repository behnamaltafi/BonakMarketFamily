#nullable enable


namespace BonakMarket.StorefrontApi.Services;

/// <summary>Exact audited provider identities and online payment amount requirements.</summary>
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

    public static bool IsValidAmount(decimal amount, string? currencyCode)
        => currencyCode == "IRR" && amount > 0 && amount <= long.MaxValue && amount == decimal.Truncate(amount);
}
