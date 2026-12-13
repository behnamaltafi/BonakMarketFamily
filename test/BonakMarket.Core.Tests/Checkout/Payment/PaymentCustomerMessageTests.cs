using NUnit.Framework;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public sealed class PaymentCustomerMessageTests
{
    [TestCase("failed")]
    [TestCase("cancelled")]
    [TestCase("expired")]
    [TestCase("unknown")]
    public void Unsuccessful_attempt_has_safe_persian_message(string status)
    {
        Assert.That(PaymentCustomerMessages.AttemptMessage(status, false, false), Does.Match(@"[\u0600-\u06FF]"));
    }

    [Test]
    public void Unresolved_payment_does_not_suggest_another_payment()
    {
        var message = PaymentCustomerMessages.AttemptMessage("failed", true, false);
        Assert.That(message, Does.Contain("پرداخت دیگری انجام ندهید"));
        Assert.That(PaymentCustomerMessages.AttemptMessage("failed", true, true), Is.Null);
        Assert.That(PaymentCustomerMessages.AttemptMessage("awaiting_payment", false, false), Is.Null);
    }
}
