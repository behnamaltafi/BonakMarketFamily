using System.Collections.Generic;
using Microsoft.Extensions.Primitives;
using NUnit.Framework;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public class PardakhtNovinCallbackInputTests
{
    [Test]
    public void Only_token_is_used_from_callback_fields()
    {
        var fields = new Dictionary<string, StringValues>
        {
            ["Token"] = "token-123", ["Amount"] = "1", ["Status"] = "0", ["Rrn"] = "1234"
        };
        Assert.That(PardakhtNovinCallbackInput.TryReadToken(fields, out var token), Is.True);
        Assert.That(token, Is.EqualTo("token-123"));
    }

    [Test]
    public void Duplicate_tokens_and_aliases_are_rejected()
    {
        var fields = new Dictionary<string, StringValues> { ["Token"] = "token-123", ["token"] = "token-123" };
        Assert.That(PardakhtNovinCallbackInput.TryReadToken(fields, out var token), Is.False);
        Assert.That(token, Is.Null);

        fields = new() { ["Token"] = new StringValues(new[] { "token-123", "token-123" }) };
        Assert.That(PardakhtNovinCallbackInput.TryReadToken(fields, out token), Is.False);
        Assert.That(token, Is.Null);
    }

    [TestCase("")]
    [TestCase("../other")]
    [TestCase("https://evil.example/")]
    public void Malformed_tokens_are_rejected(string value)
        => Assert.That(PardakhtNovinCallbackInput.TryReadToken(
            new Dictionary<string, StringValues> { ["Token"] = value }, out _), Is.False);

    [Test]
    public void Missing_token_is_rejected()
        => Assert.That(PardakhtNovinCallbackInput.TryReadToken(
            new Dictionary<string, StringValues> { ["Status"] = "0" }, out _), Is.False);
}
