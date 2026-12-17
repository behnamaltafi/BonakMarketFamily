using System;
using System.Security.Cryptography;
using System.Globalization;
using Microsoft.AspNetCore.DataProtection;
using NUnit.Framework;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public class PardakhtNovinCredentialTests
{
    [Test]
    public void Credential_is_bound_to_store_account_and_version()
    {
        var protection = new EphemeralDataProtectionProvider();
        var account = Guid.NewGuid();
        var version = Guid.NewGuid();
        const string pin = "synthetic-merchant-pin";
        var ciphertext = PardakhtNovinCredentialProtection.ForConfiguration(protection, 1, account, version).Protect(pin);

        Assert.That(ciphertext, Is.Not.EqualTo(pin));
        Assert.That(PardakhtNovinCredentialProtection.ForConfiguration(protection, 1, account, version).Unprotect(ciphertext),
            Is.EqualTo(pin));
        Assert.Throws<CryptographicException>(() =>
            PardakhtNovinCredentialProtection.ForConfiguration(protection, 2, account, version).Unprotect(ciphertext));
        Assert.Throws<CryptographicException>(() =>
            PardakhtNovinCredentialProtection.ForConfiguration(protection, 1, Guid.NewGuid(), version).Unprotect(ciphertext));
        Assert.Throws<CryptographicException>(() =>
            PardakhtNovinCredentialProtection.ForConfiguration(protection, 1, account, Guid.NewGuid()).Unprotect(ciphertext));
    }

    [TestCase("BonakMarket.PaymentGateway.PardakhtNovin.CorporationPin.v1", "pna")]
    [TestCase("BonakMarket.PaymentGateway.Zarinpal.MerchantId.v1", "zarinpal")]
    [TestCase("BonakMarket.PaymentGateway.Behpardakht.Credentials.v1", "behpardakht")]
    public void Existing_protection_purpose_remains_compatible(string purpose, string provider)
    {
        var protection = new EphemeralDataProtectionProvider();
        var account = Guid.NewGuid();
        var version = Guid.NewGuid();
        const int storeId = 7;
        const string credential = "synthetic-credential";
        var original = protection.CreateProtector(purpose, storeId.ToString(CultureInfo.InvariantCulture),
            account.ToString("N"), version.ToString("N"));
        var current = provider switch
        {
            "pna" => PardakhtNovinCredentialProtection.ForConfiguration(protection, storeId, account, version),
            "zarinpal" => ZarinpalCredentialProtection.ForConfiguration(protection, storeId, account, version),
            "behpardakht" => BehpardakhtCredentialProtection.ForConfiguration(protection, storeId, account, version),
            _ => throw new ArgumentException(nameof(provider))
        };

        Assert.That(current.Unprotect(original.Protect(credential)), Is.EqualTo(credential));
        Assert.That(original.Unprotect(current.Protect(credential)), Is.EqualTo(credential));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" ")]
    [TestCase(" pin")]
    [TestCase("pin ")]
    [TestCase("pi\nn")]
    public void Invalid_pin_is_rejected(string value)
        => Assert.That(PardakhtNovinCredentialProtection.IsValidPin(value), Is.False);

    [Test]
    public void Valid_pin_is_preserved_and_length_is_bounded()
    {
        Assert.That(PardakhtNovinCredentialProtection.IsValidPin("abc-123"), Is.True);
        Assert.That(PardakhtNovinCredentialProtection.IsValidPin(new string('a', 1025)), Is.False);
    }

    [Test]
    public void No_global_store_or_empty_merchant_identity()
    {
        var provider = new EphemeralDataProtectionProvider();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PardakhtNovinCredentialProtection.ForConfiguration(provider, 0, Guid.NewGuid(), Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() =>
            PardakhtNovinCredentialProtection.ForConfiguration(provider, 1, Guid.Empty, Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() =>
            PardakhtNovinCredentialProtection.ForConfiguration(provider, 1, Guid.NewGuid(), Guid.Empty));
    }
}
