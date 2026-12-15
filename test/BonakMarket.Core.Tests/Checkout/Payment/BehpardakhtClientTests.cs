using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using NUnit.Framework;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public sealed class BehpardakhtClientTests
{
    private static readonly DateTime Now = new(2026, 12, 4, 18, 0, 0, DateTimeKind.Utc);
    private static readonly Uri Callback = new("https://example.test/payment/callback");
    private static BehpardakhtCredentials Credentials => new()
    {
        TerminalId = 123,
        UserName = "synthetic-user",
        Password = "test<&password"
    };
    private static PaymentAttempt Attempt(PaymentAmountUnit unit = PaymentAmountUnit.Rial)
    {
        var attempt = new PaymentAttempt(42, 1, BehpardakhtProvider.SystemName,
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1000m, "IRR", unit, Now) { Id = 123 };
        attempt.BindOrderIdentity(Guid.NewGuid(), 1, Now);
        attempt.BeginInitiation(Now);
        return attempt;
    }

    private static PaymentAttempt Verifying()
    {
        var attempt = Attempt();
        attempt.RecordAuthority("AbC123", null, Now);
        attempt.BeginVerification(Now, "456");
        return attempt;
    }

    private static string Reply(string operation, string value)
        => $"<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><b:{operation}Response xmlns:b=\"http://interfaces.core.sw.bps.com/\"><return>{value}</return></b:{operation}Response></s:Body></s:Envelope>";

    [Test]
    public async Task Pay_uses_persisted_rials_and_stable_order_id_and_form_post_origin()
    {
        var handler = new Stub(Reply("bpPayRequest", "0,AbC123"));
        using var http = new HttpClient(handler);
        var result = await new BehpardakhtClient(http).RequestAsync(Attempt(), Credentials, Callback,
            new DateTimeOffset(Now), CancellationToken.None);
        Assert.That(result.Status, Is.EqualTo(0));
        Assert.That(result.RefId, Is.EqualTo("AbC123"));
        Assert.That(BehpardakhtSaleResult.PaymentFormAction.AbsoluteUri,
            Is.EqualTo("https://bpm.shaparak.ir/pgwchannel/startpay.mellat"));
        Assert.That(handler.Url, Is.EqualTo("https://bpm.shaparak.ir/pgwchannel/services/pgw"));
        XNamespace soap = "http://schemas.xmlsoap.org/soap/envelope/";
        XNamespace bank = "http://interfaces.core.sw.bps.com/";
        var operation = XDocument.Parse(handler.Body).Root.Element(soap + "Body").Element(bank + "bpPayRequest");
        Assert.That(operation.Element("amount").Value, Is.EqualTo("1000"));
        Assert.That(operation.Element("orderId").Value, Is.EqualTo("123"));
        Assert.That(operation.Element("terminalId").Value, Is.EqualTo("123"));
        Assert.That(operation.Element("userPassword").Value, Is.EqualTo(Credentials.Password));
        Assert.That(operation.Element("callBackUrl").Value, Is.EqualTo(Callback.AbsoluteUri));
        Assert.That(operation.Element("localDate").Value, Is.EqualTo("20261204"));
        Assert.That(operation.Element("localTime").Value, Is.EqualTo("213000"));
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    [TestCase("0")]
    [TestCase("0,https://evil.example")]
    [TestCase("0,AbC123,duplicate")]
    [TestCase("1,AbC123")]
    public async Task Malformed_or_failed_bank_reply_has_no_authority(string value)
    {
        using var http = new HttpClient(new Stub(Reply("bpPayRequest", value)));
        var result = await new BehpardakhtClient(http).RequestAsync(Attempt(), Credentials, Callback,
            new DateTimeOffset(Now), CancellationToken.None);
        Assert.That(result.RefId, Is.Null);
    }

    [Test]
    public async Task Dtd_and_http_errors_are_unknown_and_not_retried()
    {
        foreach (var handler in new[]
        {
            new Stub("<!DOCTYPE x [<!ENTITY test 'value'>]><x>&test;</x>"),
            new Stub(Reply("bpPayRequest", "0,AbC123"), HttpStatusCode.ServiceUnavailable)
        })
        {
            using var http = new HttpClient(handler);
            var result = await new BehpardakhtClient(http).RequestAsync(Attempt(), Credentials, Callback,
                new DateTimeOffset(Now), CancellationToken.None);
            Assert.That(result.Status, Is.Null);
            Assert.That(result.RefId, Is.Null);
            Assert.That(handler.Calls, Is.EqualTo(1));
        }
    }

    [TestCase("abc123", "0", "123", "42")]
    [TestCase("AbC123", "0", "999", "42")]
    [TestCase("AbC123", "17", "123", "42")]
    [TestCase("AbC123", "0", "123", "0")]
    public void Mismatched_callback_is_rejected_before_network(string refId, string code, string orderId, string reference)
    {
        var handler = new Stub(Reply("bpVerifySettleRequest", "0"));
        using var http = new HttpClient(handler);
        var input = new BehpardakhtCallbackInput(refId, code, orderId, reference);
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await new BehpardakhtClient(http).VerifySettleAsync(Verifying(), Credentials, input, CancellationToken.None));
        Assert.That(handler.Calls, Is.Zero);
    }

    [Test]
    public async Task Combined_verification_is_observation_only()
    {
        var handler = new Stub(Reply("bpVerifySettleRequest", "0"));
        using var http = new HttpClient(handler);
        var attempt = Verifying();
        var result = await new BehpardakhtClient(http).VerifySettleAsync(attempt, Credentials,
            new BehpardakhtCallbackInput("AbC123", "0", "123", "456"), CancellationToken.None);
        Assert.That(result, Is.EqualTo(0));
        Assert.That(handler.Body, Does.Contain("<saleReferenceId>456</saleReferenceId>"));
        Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Verifying));
        Assert.That(attempt.ApplicationStatus, Is.EqualTo(PaymentApplicationStatus.NotApplied));
        Assert.That(attempt.HoldsOrderReservation, Is.True);
    }

    [Test]
    public async Task Reversal_uses_original_sale_reference_without_mutating_attempt()
    {
        var attempt = Verifying();
        attempt.RecordConfirmationObservation(43, null, null, false, Now);
        var credentials = Credentials;
        credentials.StandardSaleAmountConfirmed = true;
        var handler = new Stub(Reply("bpReversalRequest", "0"));
        using var http = new HttpClient(handler);
        var result = await new BehpardakhtClient(http).SubmitReversalAsync(
            attempt, credentials, 123, Now.AddMinutes(1), CancellationToken.None);
        Assert.That(result, Is.EqualTo(0));
        Assert.That(handler.Body, Does.Contain("<saleOrderId>123</saleOrderId>"));
        Assert.That(handler.Body, Does.Contain("<saleReferenceId>456</saleReferenceId>"));
        Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Unknown));
        Assert.That(attempt.HoldsOrderReservation, Is.True);
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    [Test]
    public void Reversal_after_window_fails_before_network()
    {
        var attempt = Verifying();
        attempt.RecordConfirmationObservation(43, null, null, false, Now);
        var credentials = Credentials;
        credentials.StandardSaleAmountConfirmed = true;
        var handler = new Stub(Reply("bpReversalRequest", "0"));
        using var http = new HttpClient(handler);
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await new BehpardakhtClient(http).SubmitReversalAsync(
                attempt, credentials, 123, Now.AddHours(4), CancellationToken.None));
        Assert.That(handler.Calls, Is.Zero);
    }

    [TestCase("0, 183800538958", true)]
    [TestCase("0", false)]
    [TestCase("0,0", false)]
    [TestCase("43", false)]
    public async Task Refund_submission_is_pending_only_and_uses_unique_request_id(string reply, bool accepted)
    {
        var attempt = Verifying();
        attempt.RecordVerifiedPayment(attempt.Authority, "456", attempt.GatewayAmount, PaymentAmountUnit.Rial, Now);
        attempt.MarkApplied(Now);
        var credentials = Credentials;
        credentials.StandardSaleAmountConfirmed = true;
        credentials.RefundContractConfirmed = true;
        var handler = new Stub(Reply("bpRefundRequest", reply));
        using var http = new HttpClient(handler);
        const long requestId = 2147483648L;
        var result = await new BehpardakhtClient(http).SubmitRefundAsync(attempt, credentials, requestId, 500, CancellationToken.None);
        Assert.That(result.AcceptedPending, Is.EqualTo(accepted));
        Assert.That(handler.Body, Does.Contain("<orderId>2147483648</orderId>"));
        Assert.That(handler.Body, Does.Contain("<saleOrderId>123</saleOrderId>"));
        Assert.That(handler.Body, Does.Contain("<saleReferenceId>456</saleReferenceId>"));
        Assert.That(handler.Body, Does.Contain("<refundAmount>500</refundAmount>"));
        Assert.That(attempt.ApplicationStatus, Is.EqualTo(PaymentApplicationStatus.Applied));
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    [TestCase(0)]
    [TestCase(1001)]
    public void Refund_outside_original_amount_fails_before_network(long amount)
    {
        var attempt = Verifying();
        attempt.RecordVerifiedPayment(attempt.Authority, "456", attempt.GatewayAmount, PaymentAmountUnit.Rial, Now);
        attempt.MarkApplied(Now);
        var credentials = Credentials;
        credentials.StandardSaleAmountConfirmed = true;
        credentials.RefundContractConfirmed = true;
        var handler = new Stub(Reply("bpRefundRequest", "0,123"));
        using var http = new HttpClient(handler);
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await new BehpardakhtClient(http).SubmitRefundAsync(attempt, credentials, 2147483648L, amount, CancellationToken.None));
        Assert.That(handler.Calls, Is.Zero);
    }

    [Test]
    public void Toman_intent_is_rejected_before_network()
    {
        var handler = new Stub(Reply("bpPayRequest", "0,AbC123"));
        using var http = new HttpClient(handler);
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await new BehpardakhtClient(http).RequestAsync(Attempt(PaymentAmountUnit.Toman), Credentials, Callback,
                new DateTimeOffset(Now), CancellationToken.None));
        Assert.That(handler.Calls, Is.Zero);
    }

    private sealed class Stub(string reply, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public string Url { get; private set; }
        public string Body { get; private set; }
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Url = request.RequestUri.AbsoluteUri;
            Body = await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(reply, Encoding.UTF8, "text/xml") };
        }
    }
}
