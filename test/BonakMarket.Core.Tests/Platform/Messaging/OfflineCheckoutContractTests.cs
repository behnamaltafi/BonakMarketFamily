using NUnit.Framework;
using Microsoft.Extensions.Configuration;
using System.Collections.Generic;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public class OfflineCheckoutContractTests
{
    [TestCase("Payments.CashOnDelivery", true)]
    [TestCase("Payments.Prepayment", true)]
    [TestCase("Payments.PardakhtNovin", false)]
    [TestCase("Payments.Zarinpal", false)]
    [TestCase("Payments.Behpardakht", false)]
    [TestCase("ThirdParty.Provider", false)]
    public void Scheduled_checkout_candidate_payment_names_are_offline_only(string name, bool expected)
        => Assert.That(OfflineCheckoutPolicy.IsSupportedName(name), Is.EqualTo(expected));

    [Test]
    public void Only_known_offline_provider_implementations_are_allowed()
    {
        Assert.That(OfflineCheckoutPolicy.IsSupported("Payments.CashOnDelivery",
            "BonakMarket.OfflinePayment.CashOnDeliveryProvider", "BonakMarket.OfflinePayment"), Is.True);
        Assert.That(OfflineCheckoutPolicy.IsSupported("Payments.Prepayment",
            "ThirdParty.Provider", "BonakMarket.OfflinePayment"), Is.False);
        Assert.That(OfflineCheckoutPolicy.IsSupported("Payments.PayPal",
            "ThirdParty.Provider", "PayPal"), Is.False);
    }

    [TestCase(OnlineCheckoutPolicy.PardakhtNovin, "BonakMarket.PaymentGateway.Providers.PardakhtNovin.PardakhtNovinProvider")]
    [TestCase(OnlineCheckoutPolicy.Zarinpal, "BonakMarket.PaymentGateway.Providers.Zarinpal.ZarinpalProvider")]
    [TestCase(OnlineCheckoutPolicy.Behpardakht, "BonakMarket.PaymentGateway.Providers.Behpardakht.BehpardakhtProvider")]
    public void Online_allowlist_is_exact_and_configuration_cannot_release_a_gateway(string systemName, string implementation)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        {
            ["StorefrontApi:EnableOnlineCheckout"] = "true"
        }).Build();

        Assert.That(OnlineCheckoutPolicy.IsSupported(systemName, implementation, OnlineCheckoutPolicy.ModuleName), Is.True);
        Assert.That(OnlineCheckoutPolicy.IsSupported(systemName, "ThirdParty.Provider", OnlineCheckoutPolicy.ModuleName), Is.False);
        Assert.That(OnlineCheckoutPolicy.IsSupported(systemName, implementation, "Other.Module"), Is.False);
        Assert.That(OnlineCheckoutPolicy.IsEnabled(configuration, systemName), Is.False);
        Assert.That(OfflineCheckoutPolicy.IsSupported(systemName, implementation, OnlineCheckoutPolicy.ModuleName), Is.False);
    }

    [Test]
    public void Online_amount_requires_positive_whole_rials()
    {
        Assert.That(OnlineCheckoutPolicy.IsValidAmount(1000m, "IRR"), Is.True);
        Assert.That(OnlineCheckoutPolicy.IsValidAmount(0m, "IRR"), Is.False);
        Assert.That(OnlineCheckoutPolicy.IsValidAmount(1.5m, "IRR"), Is.False);
        Assert.That(OnlineCheckoutPolicy.IsValidAmount(1000m, "IRT"), Is.False);
    }

    [TestCase("00000000-0000-0000-0000-000000000000", false)]
    [TestCase("invalid", false)]
    [TestCase("d860dc5c-788b-48e1-abf5-5e3636cffc4a", true)]
    public void Idempotency_key_must_be_a_nonempty_guid(string key, bool expected)
        => Assert.That(OfflineCheckoutPolicy.IsValidKey(key), Is.EqualTo(expected));
}
