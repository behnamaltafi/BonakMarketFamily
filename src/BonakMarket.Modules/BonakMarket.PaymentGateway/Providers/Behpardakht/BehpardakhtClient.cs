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

namespace BonakMarket.PaymentGateway.Providers.Behpardakht;

/// <summary>Provisional SOAP transport; not connected to checkout or settlement.</summary>
internal sealed class BehpardakhtClient(HttpClient http)
{
    private const string Endpoint = "https://bpm.shaparak.ir/pgwchannel/services/pgw";
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Bank = "http://interfaces.core.sw.bps.com/";

    internal Task<string> RequestAsync(PaymentAttempt attempt, BehpardakhtCredentials credentials,
        Uri callback, DateTime localTime, CancellationToken ct)
    {
        Validate(attempt, credentials, PaymentAttemptStatus.Initiating);
        if (attempt.Authority != null || callback == null || !callback.IsAbsoluteUri ||
            callback.Scheme != Uri.UriSchemeHttps || callback.UserInfo.Length != 0 || callback.Fragment.Length != 0)
        {
            throw new InvalidOperationException("Invalid payment request.");
        }

        return SendAsync("bpPayRequest", credentials, ct,
            Field("orderId", attempt.Id), Field("amount", attempt.GatewayAmount),
            new XElement("localDate", localTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture)),
            new XElement("localTime", localTime.ToString("HHmmss", CultureInfo.InvariantCulture)),
            new XElement("additionalData", ""), new XElement("callBackUrl", callback.AbsoluteUri),
            Field("payerId", 0));
    }

    internal Task<string> VerifyAsync(PaymentAttempt attempt, BehpardakhtCredentials credentials,
        long saleReferenceId, CancellationToken ct)
        => ConfirmAsync("bpVerifyRequest", attempt, credentials, saleReferenceId, ct);

    internal Task<string> SettleAsync(PaymentAttempt attempt, BehpardakhtCredentials credentials,
        long saleReferenceId, CancellationToken ct)
        => ConfirmAsync("bpSettleRequest", attempt, credentials, saleReferenceId, ct);

    internal Task<string> InquiryAsync(PaymentAttempt attempt, BehpardakhtCredentials credentials,
        long saleReferenceId, CancellationToken ct)
        => ConfirmAsync("bpInquiryRequest", attempt, credentials, saleReferenceId, ct);

    private Task<string> ConfirmAsync(string operation, PaymentAttempt attempt,
        BehpardakhtCredentials credentials, long saleReferenceId, CancellationToken ct)
    {
        Validate(attempt, credentials, PaymentAttemptStatus.Verifying);
        if (string.IsNullOrWhiteSpace(attempt.Authority) || saleReferenceId <= 0 ||
            !attempt.ConfirmationStartedOnUtc.HasValue)
        {
            throw new InvalidOperationException("A committed confirmation claim is required.");
        }

        return SendAsync(operation, credentials, ct, Field("orderId", attempt.Id),
            Field("saleOrderId", attempt.Id), Field("saleReferenceId", saleReferenceId));
    }

    private static void Validate(PaymentAttempt attempt, BehpardakhtCredentials credentials, PaymentAttemptStatus status)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (attempt.Id <= 0 || attempt.ProviderSystemName != BehpardakhtProvider.SystemName ||
            attempt.CurrencyCode != "IRR" || attempt.GatewayAmountUnit != PaymentAmountUnit.Rial ||
            attempt.GatewayAmount <= 0 || attempt.GatewayAmount != attempt.Amount ||
            !attempt.HoldsOrderReservation || attempt.Status != status ||
            !BehpardakhtCredentialProtection.IsValidCredentials(System.Text.Json.JsonSerializer.Serialize(credentials)))
        {
            throw new InvalidOperationException("Invalid Behpardakht payment intent.");
        }
    }

    private static XElement Field(string name, long value)
        => new(name, value.ToString(CultureInfo.InvariantCulture));

    private async Task<string> SendAsync(string operation, BehpardakhtCredentials credentials,
        CancellationToken ct, params XElement[] fields)
    {
        var request = new XElement(Soap + "Envelope",
            new XElement(Soap + "Body", new XElement(Bank + operation,
                Field("terminalId", credentials.TerminalId), new XElement("userName", credentials.UserName),
                new XElement("userPassword", credentials.Password), fields)));

        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, Endpoint);
            message.Headers.TryAddWithoutValidation("SOAPAction", "\"\"");
            message.Content = new StringContent(request.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml");
            using var response = await http.SendAsync(message, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length == 0 || bytes.Length > 65536)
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
            var document = XDocument.Load(reader);
            var bodies = document.Root?.Elements(Soap + "Body").ToArray();
            if (document.Root?.Name != Soap + "Envelope" || bodies?.Length != 1)
            {
                return null;
            }
            var replies = bodies[0].Elements().ToArray();
            if (replies.Length != 1 || replies[0].Name != Bank + (operation + "Response"))
            {
                return null;
            }
            var values = replies[0].Elements().ToArray();
            return values.Length == 1 && values[0].Name.LocalName == "return" &&
                !values[0].HasElements && values[0].Value.Length <= 256 ? values[0].Value : null;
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
}
