using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Primitives;
using NUnit.Framework;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public sealed class ZarinpalClientTests
{
    private static readonly DateTime Now = new(2026, 12, 4, 18, 0, 0, DateTimeKind.Utc);
    private static readonly Uri Callback = new("https://example.test/payment/callback");
    private const string Merchant = "d860dc5c-788b-48e1-abf5-5e3636cffc4a";
    private static readonly string Authority = "A" + new string('0', 32) + "123";

    private static PaymentAttempt Attempt(PaymentAmountUnit unit = PaymentAmountUnit.Rial)
    {
        var attempt = new PaymentAttempt(42, 1, ZarinpalProvider.SystemName, Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), 1000m, "IRR", unit, Now) { Id = 123 };
        attempt.BindOrderIdentity(Guid.NewGuid(), 1, Now);
        attempt.BeginInitiation(Now);
        return attempt;
    }

    private static PaymentAttempt Verifying()
    {
        var attempt = Attempt();
        attempt.RecordAuthority(Authority, null, Now);
        attempt.BeginVerification(Now);
        return attempt;
    }

    [Test]
    public async Task Request_sends_exact_rial_amount_and_fixed_url()
    {
        var handler = new Stub(JsonSerializer.Serialize(new { data = new { code = 100, authority = Authority }, errors = Array.Empty<int>() }));
        using var http = new HttpClient(handler);
        var result = await new ZarinpalClient(http).RequestAsync(Attempt(), Merchant, Callback, CancellationToken.None);
        Assert.That(result.Authority, Is.EqualTo(Authority));
        Assert.That(result.RedirectUrl.AbsoluteUri, Is.EqualTo("https://www.zarinpal.com/pg/StartPay/" + Authority));
        Assert.That(handler.Url, Is.EqualTo("https://api.zarinpal.com/pg/v4/payment/request.json"));
        using var json = JsonDocument.Parse(handler.Body);
        Assert.That(json.RootElement.GetProperty("amount").GetInt64(), Is.EqualTo(1000));
        Assert.That(json.RootElement.GetProperty("currency").GetString(), Is.EqualTo("IRR"));
        Assert.That(json.RootElement.GetProperty("merchant_id").GetString(), Is.EqualTo(Merchant));
        Assert.That(json.RootElement.GetProperty("callback_url").GetString(), Is.EqualTo(Callback.AbsoluteUri));
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    [TestCase(100)]
    [TestCase(101)]
    public async Task Verify_is_observation_only(int code)
    {
        var handler = new Stub(JsonSerializer.Serialize(new { data = new { code, ref_id = 123456L }, errors = Array.Empty<int>() }));
        using var http = new HttpClient(handler);
        var attempt = Verifying();
        var result = await new ZarinpalClient(http).VerifyAsync(attempt, Merchant, CancellationToken.None);
        Assert.That(result.HasMatchingReference, Is.True);
        Assert.That(result.ReferenceId, Is.EqualTo("123456"));
        using var json = JsonDocument.Parse(handler.Body);
        Assert.That(json.RootElement.GetProperty("amount").GetInt64(), Is.EqualTo(1000));
        Assert.That(json.RootElement.GetProperty("authority").GetString(), Is.EqualTo(Authority));
        Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Verifying));
        Assert.That(attempt.ReferenceId, Is.Null);
        Assert.That(attempt.HoldsOrderReservation, Is.True);
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    [TestCase("""{"data":{"code":100,"ref_id":0},"errors":[]}""")]
    [TestCase("""{"data":{"code":101,"ref_id":123,"amount":999},"errors":[]}""")]
    [TestCase("""{"data":{"code":100,"Code":101,"ref_id":123},"errors":[]}""")]
    [TestCase("""{"data":{"code":100,"ref_id":123},"errors":{"code":-1}}""")]
    [TestCase("""{"data":{"code":100,"ref_id":"abc"},"errors":[]}""")]
    public async Task Ambiguous_reply_is_not_matching(string body)
    {
        using var http = new HttpClient(new Stub(body));
        var result = await new ZarinpalClient(http).VerifyAsync(Verifying(), Merchant, CancellationToken.None);
        Assert.That(result.HasMatchingReference, Is.False);
    }

    [TestCase("VERIFIED")]
    [TestCase("PAID")]
    [TestCase("IN_BANK")]
    [TestCase("FAILED")]
    [TestCase("REVERSED")]
    public async Task Inquiry_returns_status_without_verifying_or_mutating(string status)
    {
        var handler = new Stub(JsonSerializer.Serialize(new { data = new { code = 100, status }, errors = Array.Empty<int>() }));
        using var http = new HttpClient(handler);
        var attempt = Verifying();
        Assert.That(await new ZarinpalClient(http).InquiryAsync(attempt, Merchant, CancellationToken.None), Is.EqualTo(status));
        Assert.That(handler.Url, Is.EqualTo("https://payment.zarinpal.com/pg/v4/payment/inquiry.json"));
        using var json = JsonDocument.Parse(handler.Body);
        Assert.That(json.RootElement.GetProperty("authority").GetString(), Is.EqualTo(Authority));
        Assert.That(json.RootElement.GetProperty("merchant_id").GetString(), Is.EqualTo(Merchant));
        Assert.That(handler.Calls, Is.EqualTo(1));
        Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Verifying));
        Assert.That(attempt.ReferenceId, Is.Null);
    }

    [TestCase("PAID")]
    [TestCase("IN_BANK")]
    [TestCase("FAILED")]
    [TestCase("REVERSED")]
    public async Task Repeat_verification_requires_verified_inquiry(string status)
    {
        var handler = new Stub(JsonSerializer.Serialize(new { data = new { code = 100, status }, errors = Array.Empty<int>() }));
        using var http = new HttpClient(handler);
        var result = await new ZarinpalClient(http).RecoverVerifiedAsync(Verifying(), Merchant, CancellationToken.None);
        Assert.That(result.HasMatchingReference, Is.False);
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    [Test]
    public async Task HTTP_error_is_unknown_without_retry()
    {
        var handler = new Stub("{}", HttpStatusCode.ServiceUnavailable);
        using var http = new HttpClient(handler);
        var result = await new ZarinpalClient(http).VerifyAsync(Verifying(), Merchant, CancellationToken.None);
        Assert.That(result.Status, Is.Null);
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    [Test]
    public void Toman_intent_fails_before_network()
    {
        var handler = new Stub("{}");
        using var http = new HttpClient(handler);
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await new ZarinpalClient(http).RequestAsync(Attempt(PaymentAmountUnit.Toman), Merchant, Callback, CancellationToken.None));
        Assert.That(handler.Calls, Is.Zero);
    }

    [Test]
    public void Callback_requires_one_exact_authority_and_status()
    {
        var fields = new List<KeyValuePair<string, StringValues>>
        {
            new("Authority", Authority), new("Status", "OK")
        };
        Assert.That(ZarinpalCallbackInput.TryParse(fields, out var input), Is.True);
        Assert.That(input.TryMatch(Verifying()), Is.True);
        fields.Add(new("authority", Authority));
        Assert.That(ZarinpalCallbackInput.TryParse(fields, out _), Is.False);
        Assert.That(new ZarinpalCallbackInput(Authority, "NOK").TryMatch(Verifying()), Is.False);
    }

    [Test]
    public void Behpardakht_rejects_duplicate_callback_reference()
    {
        var fields = new List<KeyValuePair<string, StringValues>>
        {
            new("RefId", "Ab123"), new("ResCode", "0"), new("SaleOrderId", "123"), new("SaleReferenceId", "456")
        };
        Assert.That(BehpardakhtCallbackInput.TryParse(fields, out _), Is.True);
        fields.Add(new("salereferenceid", "456"));
        Assert.That(BehpardakhtCallbackInput.TryParse(fields, out _), Is.False);
    }

    private sealed class Stub(string body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public string Url { get; private set; }
        public string Body { get; private set; }
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Url = request.RequestUri.AbsoluteUri;
            Body = await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
