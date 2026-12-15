using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public class PardakhtNovinClientTests
{
    private static readonly DateTime Now = new(2026, 12, 4, 18, 0, 0, DateTimeKind.Utc);
    private static readonly Uri Callback = new("https://example.test/payments/callback");
    private const string Pin = "synthetic-pin";

    private static PaymentAttempt Attempt(PaymentAmountUnit unit = PaymentAmountUnit.Rial)
    {
        var attempt = new PaymentAttempt(42, 1, "Payments.PardakhtNovin", Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), 1000m, "IRR", unit, Now) { Id = 123 };
        attempt.BeginInitiation(Now);
        return attempt;
    }

    private static PaymentAttempt Verifying()
    {
        var attempt = Attempt();
        attempt.RecordAuthority("token-123", null, Now);
        attempt.BeginVerification(Now);
        return attempt;
    }

    [Test]
    public async Task Request_uses_exact_rials_and_stable_invoice_and_fixed_host()
    {
        var handler = new Stub("""{"status":0,"token":"token-123"}""");
        using var http = new HttpClient(handler);
        var client = new PardakhtNovinClient(http);
        var result = await client.RequestAsync(Attempt(), Pin, Callback, CancellationToken.None);
        Assert.That(result.HasToken, Is.True);
        Assert.That(result.RedirectUrl.AbsoluteUri, Is.EqualTo("https://pna.shaparak.ir/mhui/home/index/token-123"));
        Assert.That(handler.Url, Is.EqualTo("https://pna.shaparak.ir/mhipg/api/Payment/NormalSale"));
        using var body = JsonDocument.Parse(handler.Body);
        Assert.That(body.RootElement.GetProperty("Amount").GetInt64(), Is.EqualTo(1000));
        Assert.That(body.RootElement.GetProperty("OrderId").GetString(), Is.EqualTo("123"));
        Assert.That(body.RootElement.GetProperty("CorporationPin").GetString(), Is.EqualTo(Pin));
        Assert.That(body.RootElement.GetProperty("CallBackUrl").GetString(), Is.EqualTo(Callback.AbsoluteUri));
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    [TestCase("""{"status":0,"token":"https://evil.example"}""")]
    [TestCase("""{"status":0,"token":".."}""")]
    [TestCase("""{"status":0,"token":"a%2fb"}""")]
    [TestCase("""{"status":0,"Status":1,"token":"token-123"}""")]
    [TestCase("""{"status":0}""")]
    [TestCase("""{"status":1,"token":"token-123"}""")]
    [TestCase("invalid-json")]
    public async Task Invalid_token_or_reply_never_produces_redirect(string reply)
    {
        using var http = new HttpClient(new Stub(reply));
        var result = await new PardakhtNovinClient(http).RequestAsync(Attempt(), Pin, Callback, CancellationToken.None);
        Assert.That(result.HasToken, Is.False);
    }

    [Test]
    public async Task Non_success_http_is_unknown_and_is_not_retried()
    {
        var handler = new Stub("""{"status":0,"token":"token-123"}""", HttpStatusCode.ServiceUnavailable);
        using var http = new HttpClient(handler);
        var result = await new PardakhtNovinClient(http).RequestAsync(Attempt(), Pin, Callback, CancellationToken.None);
        Assert.That(result.BankStatus, Is.Null);
        Assert.That(result.HasToken, Is.False);
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    [Test]
    public void Toman_intent_is_rejected_before_network()
    {
        var handler = new Stub("{}");
        using var http = new HttpClient(handler);
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await new PardakhtNovinClient(http).RequestAsync(Attempt(PaymentAmountUnit.Toman), Pin, Callback, CancellationToken.None));
        Assert.That(handler.Calls, Is.Zero);
    }

    [TestCase(0)]
    [TestCase(2)]
    public async Task Confirmation_is_only_an_observation_and_does_not_invent_amount(int status)
    {
        var handler = new Stub(JsonSerializer.Serialize(new { status, token = "token-123", rrn = "123456789012" }));
        using var http = new HttpClient(handler);
        var attempt = Verifying();
        var result = await new PardakhtNovinClient(http).ConfirmAsync(attempt, Pin, CancellationToken.None);
        Assert.That(result.HasMatchingConfirmation, Is.True);
        Assert.That(result.ReportedAmount, Is.Null);
        Assert.That(result.ReferenceId, Is.EqualTo("123456789012"));
        Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Verifying));
        Assert.That(attempt.ApplicationStatus, Is.EqualTo(PaymentApplicationStatus.NotApplied));
        Assert.That(handler.Url, Is.EqualTo("https://pna.shaparak.ir/mhipg/api/Payment/confirm"));
        using var body = JsonDocument.Parse(handler.Body);
        Assert.That(body.RootElement.GetProperty("Token").GetString(), Is.EqualTo(attempt.Authority));
    }

    [TestCase("""{"status":0,"token":"different","rrn":"123"}""")]
    [TestCase("""{"status":0,"token":"token-123","rrn":"0"}""")]
    [TestCase("""{"status":0,"token":"token-123","rrn":"123","amount":999}""")]
    [TestCase("""{"status":0,"token":"token-123","rrn":"123","amount":null}""")]
    [TestCase("""{"status":0,"token":"token-123","rrn":"123","errors":{}}""")]
    public async Task Confirmation_mismatch_is_not_success(string reply)
    {
        using var http = new HttpClient(new Stub(reply));
        var result = await new PardakhtNovinClient(http).ConfirmAsync(Verifying(), Pin, CancellationToken.None);
        Assert.That(result.HasMatchingConfirmation, Is.False);
    }

    [TestCase("""{"status":0,"token":"token-123","amount":1000}""", true)]
    [TestCase("""{"status":0,"token":"token-123","amount":999}""", false)]
    [TestCase("""{"status":0,"token":"other","amount":1000}""", false)]
    [TestCase("""{"status":0,"token":"token-123","Status":2,"amount":1000}""", false)]
    public async Task Inquiry_is_read_only_and_correlates_exact_amount(string reply, bool matches)
    {
        var attempt = new PaymentAttempt(42, 1, "Payments.PardakhtNovin", Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), 1000m, "IRR", PaymentAmountUnit.Rial, Now) { Id = 123 };
        attempt.BindOrderIdentity(Guid.NewGuid(), 1, Now);
        attempt.BeginInitiation(Now);
        attempt.RecordAuthority("token-123", null, Now);
        var revision = attempt.Revision;
        var handler = new Stub(reply);
        using var http = new HttpClient(handler);
        var result = await new PardakhtNovinClient(http).InquiryAsync(attempt, Pin, CancellationToken.None);
        Assert.That(result.MatchesAmount, Is.EqualTo(matches));
        Assert.That(handler.Url, Is.EqualTo("https://pna.shaparak.ir/mhipg/api/Inquiry/TransactionInfoByToken"));
        using var body = JsonDocument.Parse(handler.Body);
        Assert.That(body.RootElement.GetProperty("Token").GetString(), Is.EqualTo(attempt.Authority));
        Assert.That(body.RootElement.GetProperty("CorporationPin").GetString(), Is.EqualTo(Pin));
        Assert.That(attempt.Revision, Is.EqualTo(revision));
        Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.AwaitingPayment));
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    [TestCase(2, "token-123", 1000, "123456789012", true)]
    [TestCase(0, "token-123", 1000, "123456789012", false)]
    [TestCase(2, "other", 1000, "123456789012", false)]
    [TestCase(2, "token-123", 999, "123456789012", false)]
    [TestCase(2, "token-123", 1000, "0", false)]
    public async Task Recovery_requires_already_confirmed_code_and_exact_bank_fields(int status, string token,
        long amount, string rrn, bool expected)
    {
        var attempt = new PaymentAttempt(42, 1, "Payments.PardakhtNovin", Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), 1000m, "IRR", PaymentAmountUnit.Rial, Now) { Id = 123 };
        attempt.BindOrderIdentity(Guid.NewGuid(), 1, Now);
        attempt.BeginInitiation(Now);
        attempt.RecordAuthority("token-123", null, Now);
        attempt.BeginVerification(Now);
        var handler = new Stub(JsonSerializer.Serialize(new { status, token, amount, rrn }));
        using var http = new HttpClient(handler);
        var result = await new PardakhtNovinClient(http).InquiryAsync(attempt, Pin, CancellationToken.None);
        Assert.That(result.HasConfirmedEvidence, Is.EqualTo(expected));
        Assert.That(handler.Calls, Is.EqualTo(1));
        Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Verifying));
    }

    [TestCase(1, true)]
    [TestCase(15, false)]
    public async Task Reversal_transport_requires_unapplied_review_and_confirmation_window(int minutes, bool allowed)
    {
        var attempt = new PaymentAttempt(42, 1, "Payments.PardakhtNovin", Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), 1000m, "IRR", PaymentAmountUnit.Rial, Now) { Id = 123 };
        attempt.BindOrderIdentity(Guid.NewGuid(), 1, Now);
        attempt.BeginInitiation(Now);
        attempt.RecordAuthority("token-123", null, Now);
        attempt.BeginVerification(Now);
        attempt.RecordVerifiedPayment(attempt.Authority, "123456789012", attempt.GatewayAmount, PaymentAmountUnit.Rial, Now);
        attempt.MarkRequiresReview(Now);
        var handler = new Stub("""{"status":0,"token":"token-123"}""");
        using var http = new HttpClient(handler);
        var client = new PardakhtNovinClient(http);
        if (allowed)
        {
            Assert.That(await client.SubmitReversalAsync(attempt, Pin, Now.AddMinutes(minutes), CancellationToken.None), Is.Zero);
            Assert.That(handler.Url, Is.EqualTo("https://pna.shaparak.ir/mhipg/api/Payment/Reverse"));
            using var body = JsonDocument.Parse(handler.Body);
            Assert.That(body.RootElement.GetProperty("Token").GetString(), Is.EqualTo(attempt.Authority));
            Assert.That(handler.Calls, Is.EqualTo(1));
        }
        else
        {
            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await client.SubmitReversalAsync(attempt, Pin, Now.AddMinutes(minutes), CancellationToken.None));
            Assert.That(handler.Calls, Is.Zero);
        }
        Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
        Assert.That(attempt.HoldsOrderReservation, Is.True);
    }

    [Test]
    public void Native_provider_rejects_untrusted_direct_placement()
    {
        var provider = new PardakhtNovinProvider();
        Assert.That(provider.DisplayInPaymentMethodList, Is.False);
        Assert.ThrowsAsync<PaymentException>(async () => await provider.PreProcessPaymentAsync(new ProcessPaymentRequest()));
        Assert.ThrowsAsync<PaymentException>(async () => await provider.ProcessPaymentAsync(new ProcessPaymentRequest()));
        Assert.ThrowsAsync<PaymentException>(async () => await provider.PostProcessPaymentAsync(new PostProcessPaymentRequest()));
    }

    private sealed class Stub(string reply, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public string Url { get; private set; }
        public string Body { get; private set; }
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Url = request.RequestUri.AbsoluteUri;
            Body = await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
        }
    }
}
