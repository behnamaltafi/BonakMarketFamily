using System;
using System.Text.Json;
using NUnit.Framework;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Models;
using BonakMarket.PaymentGateway.Services;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public sealed class PaymentHandoffContractTests
{
    private static StorefrontPaymentDto Payment(string provider)
        => new(Guid.NewGuid(), 42, provider, 1000, "IRR", "awaiting_payment", "not_applied",
            new OrderStatusDto((int)PaymentStatus.Pending, "pending", "Pending"), false, false,
            DateTime.UtcNow, DateTime.UtcNow, null);

    private static OnlinePaymentStartResult Start(StorefrontPaymentDto payment, Uri url, string refId = null)
        => new(OnlinePaymentStartOutcome.AwaitingPayment, payment.PaymentId,
            PaymentAttemptStatus.AwaitingPayment, new OnlinePaymentHandoff(url, refId));

    [Test]
    public void Behpardakht_exposes_only_fixed_post_action_and_exact_ref_id_field()
    {
        var payment = Payment(OnlineCheckoutPolicy.Behpardakht);
        var url = new Uri("https://bpm.shaparak.ir/pgwchannel/startpay.mellat");
        var result = OnlinePaymentHandoffProjection.Attach(payment, Start(payment, url, "AbC123"));
        Assert.That(result.RedirectUrl, Is.Null);
        Assert.That(result.Handoff.Method, Is.EqualTo("POST"));
        Assert.That(result.NextAction, Is.EqualTo("openHandoff"));
        Assert.That(result.Handoff.Url, Is.EqualTo(url.AbsoluteUri));
        Assert.That(result.Handoff.FormFields["RefId"], Is.EqualTo("AbC123"));
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.That(document.RootElement.GetProperty("handoff").GetProperty("formFields").GetProperty("RefId").GetString(),
            Is.EqualTo("AbC123"));
    }

    [TestCase(OnlineCheckoutPolicy.PardakhtNovin, "https://pna.shaparak.ir/mhui/home/index/Token123")]
    [TestCase(OnlineCheckoutPolicy.Zarinpal, "https://www.zarinpal.com/pg/StartPay/A00000000000000000000000000000000000")]
    public void Get_gateway_preserves_legacy_redirect_url(string provider, string raw)
    {
        var payment = Payment(provider);
        var url = new Uri(raw);
        var result = OnlinePaymentHandoffProjection.Attach(payment, Start(payment, url));
        Assert.That(result.RedirectUrl, Is.EqualTo(url.AbsoluteUri));
        Assert.That(result.Handoff.Method, Is.EqualTo("GET"));
        Assert.That(result.Handoff.FormFields, Is.Null);
    }

    [TestCase("https://evil.example/pgwchannel/startpay.mellat")]
    [TestCase("https://bpm.shaparak.ir/pgwchannel/startpay.mellat?token=1")]
    [TestCase("http://bpm.shaparak.ir/pgwchannel/startpay.mellat")]
    public void Untrusted_handoff_origin_or_query_is_rejected(string raw)
    {
        var payment = Payment(OnlineCheckoutPolicy.Behpardakht);
        Assert.Throws<InvalidOperationException>(() =>
            OnlinePaymentHandoffProjection.Attach(payment, Start(payment, new Uri(raw), "AbC123")));
    }

    [TestCase("created", false, false, "recoverStart")]
    [TestCase("awaiting_payment", false, false, "pollStatus")]
    [TestCase("unknown", false, true, "pollStatus")]
    [TestCase("failed", false, false, "reviewOrder")]
    [TestCase("succeeded", true, false, "viewOrder")]
    public void Recovery_action_without_handoff_does_not_authorize_another_payment(string status, bool paid, bool reconcile, string action)
    {
        var payment = Payment(OnlineCheckoutPolicy.Behpardakht) with
        { Status = status, IsOrderPaid = paid, RequiresReconciliation = reconcile };
        Assert.That(payment.Handoff, Is.Null);
        Assert.That(payment.NextAction, Is.EqualTo(action));
    }

    [Test]
    public void Repeat_or_nonpending_attempt_cannot_expose_handoff()
    {
        var payment = Payment(OnlineCheckoutPolicy.Behpardakht);
        var initial = Start(payment, new Uri("https://bpm.shaparak.ir/pgwchannel/startpay.mellat"), "AbC123");
        Assert.That(OnlinePaymentHandoffProjection.Attach(payment,
            initial with { Outcome = OnlinePaymentStartOutcome.ExistingAttempt }).Handoff, Is.Null);
        Assert.That(OnlinePaymentHandoffProjection.Attach(payment with { Status = "unknown" }, initial).Handoff, Is.Null);
        Assert.That(OnlinePaymentHandoffProjection.Attach(payment with
        {
            OrderPaymentStatus = new OrderStatusDto((int)PaymentStatus.Authorized, "authorized", "Authorized")
        }, initial).Handoff, Is.Null);
        Assert.That(OnlinePaymentHandoffProjection.Attach(payment with { PaymentId = Guid.NewGuid() }, initial).Handoff, Is.Null);
        Assert.That(payment.Handoff, Is.Null);
    }
}
