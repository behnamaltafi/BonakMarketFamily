using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.PaymentGateway.Providers.Behpardakht;

/// <summary>Provisional SOAP 1.1 wire adapter; not connected to checkout or order settlement.</summary>
internal sealed class BehpardakhtClient(HttpClient http)
{
    private const string ServiceUrl = "https://bpm.shaparak.ir/pgwchannel/services/pgw";
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Bank = "http://interfaces.core.sw.bps.com/";

    internal async Task<BehpardakhtSaleResult> RequestAsync(PaymentAttempt attempt, BehpardakhtCredentials credentials,
        Uri callbackUrl, DateTimeOffset utcNow, CancellationToken ct)
    {
        ValidateAttempt(attempt, credentials, PaymentAttemptStatus.Initiating);
        if (attempt.Authority != null || callbackUrl == null || !callbackUrl.IsAbsoluteUri ||
            callbackUrl.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(callbackUrl.UserInfo) ||
            !string.IsNullOrEmpty(callbackUrl.Fragment))
        {
            throw new InvalidOperationException("A fresh intent and trusted HTTPS callback are required.");
        }

        var local = utcNow.ToOffset(TimeSpan.FromMinutes(210));
        var result = await CallAsync("bpPayRequest", credentials, attempt.Id, ct,
            new XElement("amount", attempt.GatewayAmount),
            new XElement("localDate", local.ToString("yyyyMMdd", CultureInfo.InvariantCulture)),
            new XElement("localTime", local.ToString("HHmmss", CultureInfo.InvariantCulture)),
            new XElement("additionalData", ""),
            new XElement("callBackUrl", callbackUrl.AbsoluteUri),
            new XElement("payerId", 0));
        if (result == null)
        {
            return new(null);
        }

        var parts = result.Split(',');
        if (!TryCode(parts[0], out int status))
        {
            return new(null);
        }

        if (status == 0)
        {
            return parts.Length == 2 && IsSafeRefId(parts[1]) ? new(0, parts[1]) : new(null);
        }

        return parts.Length == 1 ? new(status) : new(null);
    }

    /// <summary>Combined verify/settle observation. Caller must durably claim confirmation first.</summary>
    internal Task<int?> VerifySettleAsync(PaymentAttempt attempt, BehpardakhtCredentials credentials,
        BehpardakhtCallbackInput callback, CancellationToken ct)
        => ObserveAsync("bpVerifySettleRequest", attempt, credentials, callback, ct);

    /// <summary>Separate verify observation, if required by the merchant contract.</summary>
    internal Task<int?> VerifyAsync(PaymentAttempt attempt, BehpardakhtCredentials credentials,
        BehpardakhtCallbackInput callback, CancellationToken ct)
        => ObserveAsync("bpVerifyRequest", attempt, credentials, callback, ct);

    /// <summary>Separate settle observation; caller must durably establish prior verification.</summary>
    internal Task<int?> SettleAsync(PaymentAttempt attempt, BehpardakhtCredentials credentials,
        BehpardakhtCallbackInput callback, CancellationToken ct)
        => ObserveAsync("bpSettleRequest", attempt, credentials, callback, ct);

    /// <summary>Inquiry observation only; no automatic retry or reservation release.</summary>
    internal Task<int?> InquiryAsync(PaymentAttempt attempt, BehpardakhtCredentials credentials,
        BehpardakhtCallbackInput callback, CancellationToken ct)
        => ObserveAsync("bpInquiryRequest", attempt, credentials, callback, ct);

    /// <summary>Read-only recovery of a previously committed confirmation claim.</summary>
    internal async Task<int?> RecoverSettlementAsync(PaymentAttempt attempt, BehpardakhtCredentials credentials,
        CancellationToken ct)
    {
        if (attempt == null || attempt.Status is not (PaymentAttemptStatus.Unknown or PaymentAttemptStatus.Verifying))
        {
            return null;
        }
        ValidateAttempt(attempt, credentials, attempt.Status);
        if (!credentials.StandardSaleAmountConfirmed || !attempt.ConfirmationStartedOnUtc.HasValue ||
            !IsSafeRefId(attempt.Authority) ||
            !long.TryParse(attempt.ConfirmationCandidateReferenceId, NumberStyles.None, CultureInfo.InvariantCulture, out long reference) ||
            reference <= 0)
        {
            return null;
        }

        // Inquiry is about prior verification; only explicit already-settled code 45
        // establishes settlement. Neither 0 nor 43 is sufficient here.
        var result = await CallAsync("bpInquiryRequest", credentials, attempt.Id, ct,
            new XElement("saleOrderId", attempt.Id),
            new XElement("saleReferenceId", reference));
        return TryCode(result, out int status) ? status : null;
    }

    /// <summary>
    /// Wire-only reversal for a verified but unsettled sale. A future durable reversal claim
    /// must establish the absence of settlement and the merchant's allowed reversal window.
    /// Never call this from callback, checkout, or the native synchronous refund action.
    /// </summary>
    internal async Task<int?> SubmitReversalAsync(PaymentAttempt attempt, BehpardakhtCredentials credentials,
        long requestId, DateTime utcNow, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        ValidateAttempt(attempt, credentials, PaymentAttemptStatus.Unknown);
        if (!credentials.StandardSaleAmountConfirmed || requestId <= 0 ||
            !attempt.ConfirmationStartedOnUtc.HasValue || utcNow.Kind != DateTimeKind.Utc ||
            utcNow < attempt.ConfirmationStartedOnUtc.Value ||
            utcNow - attempt.ConfirmationStartedOnUtc.Value > TimeSpan.FromHours(3) ||
            attempt.ConfirmationResponseStatus != 43 ||
            attempt.ApplicationStatus != PaymentApplicationStatus.NotApplied ||
            attempt.VerifiedOnUtc.HasValue ||
            !long.TryParse(attempt.ConfirmationCandidateReferenceId, NumberStyles.None,
                CultureInfo.InvariantCulture, out long reference) || reference <= 0)
        {
            throw new InvalidOperationException("A verified, unsettled sale and a durable reversal claim are required.");
        }

        // Transport only. Do not retry or interpret a response as an order refund.
        var result = await CallAsync("bpReversalRequest", credentials, requestId, ct,
            new XElement("saleOrderId", attempt.Id),
            new XElement("saleReferenceId", reference));
        return TryCode(result, out int status) ? status : null;
    }

    /// <summary>
    /// Submits a full or partial refund to the original card, using the caller's
    /// independently persisted unique refund request ID. Code zero is acceptance only.
    /// No native order status is changed by this transport.
    /// </summary>
    internal async Task<BehpardakhtRefundSubmission> SubmitRefundAsync(PaymentAttempt attempt,
        BehpardakhtCredentials credentials, long requestId, long refundAmount, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        ValidateAttempt(attempt, credentials, PaymentAttemptStatus.Succeeded);
        // Keep refund order IDs outside the Int32 sale identity range. A durable refund
        // ledger must allocate and reserve them and enforce aggregate refundable balance.
        if (!credentials.StandardSaleAmountConfirmed || !credentials.RefundContractConfirmed || requestId <= int.MaxValue ||
            refundAmount <= 0 || refundAmount > attempt.GatewayAmount ||
            attempt.ApplicationStatus != PaymentApplicationStatus.Applied || !attempt.VerifiedOnUtc.HasValue ||
            !string.Equals(attempt.ReferenceId, attempt.ConfirmationCandidateReferenceId, StringComparison.Ordinal) ||
            !long.TryParse(attempt.ReferenceId, NumberStyles.None,
                CultureInfo.InvariantCulture, out long reference) || reference <= 0)
        {
            throw new InvalidOperationException("A settled payment and a valid reserved refund amount are required.");
        }

        var result = await CallAsync("bpRefundRequest", credentials, requestId, ct,
            new XElement("saleOrderId", attempt.Id),
            new XElement("saleReferenceId", reference),
            new XElement("refundAmount", refundAmount));
        if (result == null)
        {
            return new(null, null);
        }

        var parts = result.Split(',');
        if (!TryCode(parts[0].Trim(), out int status))
        {
            return new(null, null);
        }
        if (status != 0)
        {
            return new(status, null);
        }

        if (parts.Length != 2 || !long.TryParse(parts[1].Trim(), NumberStyles.None,
            CultureInfo.InvariantCulture, out long tracking) || tracking <= 0)
        {
            return new(null, null);
        }

        return new(status, tracking.ToString(CultureInfo.InvariantCulture));
    }

    private async Task<int?> ObserveAsync(string operation, PaymentAttempt attempt, BehpardakhtCredentials credentials,
        BehpardakhtCallbackInput callback, CancellationToken ct)
    {
        ValidateAttempt(attempt, credentials, PaymentAttemptStatus.Verifying);
        if (!attempt.ConfirmationStartedOnUtc.HasValue || attempt.ConfirmationObservedOnUtc.HasValue ||
            callback == null || !callback.TryMatch(attempt, out long reference) ||
            attempt.ConfirmationCandidateReferenceId != reference.ToString(CultureInfo.InvariantCulture))
        {
            throw new InvalidOperationException("A claimed and correlated payment is required.");
        }

        var result = await CallAsync(operation, credentials, attempt.Id, ct,
            new XElement("saleOrderId", attempt.Id),
            new XElement("saleReferenceId", reference));
        return TryCode(result, out int status) ? status : null;
    }

    private async Task<string> CallAsync(string operation, BehpardakhtCredentials credentials, long orderId,
        CancellationToken ct, params XElement[] parameters)
    {
        var requestXml = new XElement(Soap + "Envelope",
            new XAttribute(XNamespace.Xmlns + "soapenv", Soap.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "bank", Bank.NamespaceName),
            new XElement(Soap + "Body",
                new XElement(Bank + operation,
                    new XElement("terminalId", credentials.TerminalId),
                    new XElement("userName", credentials.UserName),
                    new XElement("userPassword", credentials.Password),
                    new XElement("orderId", orderId), parameters)));

        using var request = new HttpRequestMessage(HttpMethod.Post, ServiceUrl)
        {
            Content = new StringContent(requestXml.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml")
        };
        request.Headers.TryAddWithoutValidation("SOAPAction", "\"\"");
        try
        {
            using var response = await http.SendAsync(request, ct);
            var bytes = await BankResponseReader.ReadBodyAsync(response, ct);
            if (bytes == null)
            {
                return null;
            }

            using var stream = new MemoryStream(bytes);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 65536
            });
            var envelope = XDocument.Load(reader).Root;
            if (envelope?.Name != Soap + "Envelope")
            {
                return null;
            }

            var bodies = envelope.Elements(Soap + "Body").ToArray();
            if (bodies.Length != 1)
            {
                return null;
            }

            var children = bodies[0].Elements().ToArray();
            if (children.Length != 1 || children[0].Name != Bank + (operation + "Response"))
            {
                return null;
            }

            var values = children[0].Elements().ToArray();
            if (values.Length != 1 || (values[0].Name != XName.Get("return") &&
                values[0].Name != Bank + "return") || values[0].HasElements || values[0].Value.Length > 512)
            {
                return null;
            }

            return values[0].Value;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    internal static bool IsSafeRefId(string value)
        => !string.IsNullOrEmpty(value) && value.Length <= 256 && value.All(char.IsAsciiLetterOrDigit);

    private static bool TryCode(string value, out int status)
        => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out status);

    private static void ValidateAttempt(PaymentAttempt attempt, BehpardakhtCredentials credentials, PaymentAttemptStatus status)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (!OnlinePaymentPolicy.IsValidGatewayAttempt(attempt, BehpardakhtProvider.SystemName, status) ||
            !attempt.OriginalOrderGuid.HasValue || !attempt.OriginalCustomerId.HasValue)
        {
            throw new InvalidOperationException("Invalid persisted Behpardakht payment intent.");
        }

        if (credentials == null || !BehpardakhtCredentialProtection.IsValidCredentials(
            System.Text.Json.JsonSerializer.Serialize(credentials)))
        {
            throw new ArgumentException("Invalid terminal credentials.");
        }
    }
}
