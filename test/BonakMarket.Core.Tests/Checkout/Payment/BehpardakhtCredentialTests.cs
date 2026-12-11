using System;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using NUnit.Framework;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using System.Text.Json;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public sealed class BehpardakhtCredentialTests
{
    [TestCase(12, "merchant", "password", true)]
    [TestCase(0, "merchant", "password", false)]
    [TestCase(12, "", "password", false)]
    [TestCase(12, "merchant", " password", false)]
    public void Credential_requires_valid_fields(long id, string user, string password, bool expected)
        => Assert.That(BehpardakhtCredentialProtection.IsValidCredentials(JsonSerializer.Serialize(
            new BehpardakhtCredentials { TerminalId = id, UserName = user, Password = password })), Is.EqualTo(expected));

    [Test]
    public void Credential_cannot_be_decrypted_by_another_provider_store_or_version()
    {
        var protection = new EphemeralDataProtectionProvider();
        var account = Guid.NewGuid();
        var version = Guid.NewGuid();
        var merchant = JsonSerializer.Serialize(new BehpardakhtCredentials { TerminalId = 12, UserName = "merchant", Password = "password" });
        var ciphertext = BehpardakhtCredentialProtection.ForConfiguration(protection, 1, account, version).Protect(merchant);
        Assert.That(ciphertext, Is.Not.EqualTo(merchant));
        Assert.That(BehpardakhtCredentialProtection.ForConfiguration(protection, 1, account, version).Unprotect(ciphertext),
            Is.EqualTo(merchant));
        Assert.Throws<CryptographicException>(() =>
            PardakhtNovinCredentialProtection.ForConfiguration(protection, 1, account, version).Unprotect(ciphertext));
        Assert.Throws<CryptographicException>(() =>
            BehpardakhtCredentialProtection.ForConfiguration(protection, 2, account, version).Unprotect(ciphertext));
        Assert.Throws<CryptographicException>(() =>
            BehpardakhtCredentialProtection.ForConfiguration(protection, 1, account, Guid.NewGuid()).Unprotect(ciphertext));
    }

    [Test]
    public void Native_provider_rejects_untrusted_direct_placement()
    {
        var provider = new BehpardakhtProvider();
        Assert.That(provider.DisplayInPaymentMethodList, Is.False);
        Assert.ThrowsAsync<PaymentException>(async () => await provider.PreProcessPaymentAsync(new ProcessPaymentRequest()));
        Assert.ThrowsAsync<PaymentException>(async () => await provider.ProcessPaymentAsync(new ProcessPaymentRequest()));
        Assert.ThrowsAsync<PaymentException>(async () => await provider.PostProcessPaymentAsync(new PostProcessPaymentRequest()));
    }
}
