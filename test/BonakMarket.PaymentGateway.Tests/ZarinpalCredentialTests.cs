using System;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using NUnit.Framework;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Zarinpal;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public sealed class ZarinpalCredentialTests
{
    [TestCase("d860dc5c-788b-48e1-abf5-5e3636cffc4a", true)]
    [TestCase("00000000-0000-0000-0000-000000000000", false)]
    [TestCase(" d860dc5c-788b-48e1-abf5-5e3636cffc4a", false)]
    [TestCase("invalid", false)]
    [TestCase(null, false)]
    public void Merchant_id_requires_canonical_nonempty_uuid(string value, bool expected)
        => Assert.That(ZarinpalCredentialProtection.IsValidMerchantId(value), Is.EqualTo(expected));

    [Test]
    public void Credential_cannot_be_decrypted_by_another_provider_store_or_version()
    {
        var protection = new EphemeralDataProtectionProvider();
        var account = Guid.NewGuid();
        var version = Guid.NewGuid();
        var merchant = Guid.NewGuid().ToString("D");
        var ciphertext = ZarinpalCredentialProtection.ForConfiguration(protection, 1, account, version).Protect(merchant);
        Assert.That(ciphertext, Is.Not.EqualTo(merchant));
        Assert.That(ZarinpalCredentialProtection.ForConfiguration(protection, 1, account, version).Unprotect(ciphertext),
            Is.EqualTo(merchant));
        Assert.Throws<CryptographicException>(() =>
            PardakhtNovinCredentialProtection.ForConfiguration(protection, 1, account, version).Unprotect(ciphertext));
        Assert.Throws<CryptographicException>(() =>
            ZarinpalCredentialProtection.ForConfiguration(protection, 2, account, version).Unprotect(ciphertext));
        Assert.Throws<CryptographicException>(() =>
            ZarinpalCredentialProtection.ForConfiguration(protection, 1, account, Guid.NewGuid()).Unprotect(ciphertext));
    }

    [Test]
    public void Native_provider_rejects_untrusted_direct_placement()
    {
        var provider = new ZarinpalProvider();
        Assert.That(provider.DisplayInPaymentMethodList, Is.False);
        Assert.ThrowsAsync<PaymentException>(async () => await provider.PreProcessPaymentAsync(new ProcessPaymentRequest()));
        Assert.ThrowsAsync<PaymentException>(async () => await provider.ProcessPaymentAsync(new ProcessPaymentRequest()));
        Assert.ThrowsAsync<PaymentException>(async () => await provider.PostProcessPaymentAsync(new PostProcessPaymentRequest()));
    }
}
