using System;
using System.Linq;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.Behpardakht;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Stable admin route keys and native provider identities.</summary>
public static class PaymentGatewayCatalog
{
    public const string All = "all";
    public const string PardakhtNovin = "pna";
    public const string Zarinpal = "zarinpal";
    public const string Behpardakht = "behpardakht";

    public static bool IsProvider(string key) => key is PardakhtNovin or Zarinpal or Behpardakht;

    public static bool IsFilter(string key) => key == All || IsProvider(key);

    internal static IQueryable<PaymentAttempt> SupportedAttempts(IQueryable<PaymentAttempt> attempts)
        => attempts.Where(x => x.ProviderSystemName == PardakhtNovinProvider.SystemName ||
            x.ProviderSystemName == ZarinpalProvider.SystemName ||
            x.ProviderSystemName == BehpardakhtProvider.SystemName);

    internal static string SystemName(string key) => key switch
    {
        PardakhtNovin => OnlineCheckoutPolicy.PardakhtNovin,
        Zarinpal => OnlineCheckoutPolicy.Zarinpal,
        Behpardakht => OnlineCheckoutPolicy.Behpardakht,
        _ => throw new ArgumentException("Unsupported payment provider.", nameof(key))
    };

    internal static string CallbackSegment(string systemName) => systemName switch
    {
        OnlineCheckoutPolicy.PardakhtNovin => "pardakhtnovin",
        OnlineCheckoutPolicy.Zarinpal => Zarinpal,
        OnlineCheckoutPolicy.Behpardakht => Behpardakht,
        _ => throw new ArgumentException("Unsupported payment provider.", nameof(systemName))
    };

    public static string ResourceKey(string key) => "Plugins.PaymentGateway.Dashboard.Provider." + key;
}
