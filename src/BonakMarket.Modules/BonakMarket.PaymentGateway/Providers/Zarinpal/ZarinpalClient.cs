using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Providers.Zarinpal;

/// <summary>Provisional v4 transport. Only a durable, exclusive intent may call the PSP.</summary>
internal sealed class ZarinpalClient(HttpClient http)
{
    private const string RequestUrl = "https://api.zarinpal.com/pg/v4/payment/request.json";
    private const string VerifyUrl = "https://api.zarinpal.com/pg/v4/payment/verify.json";
    internal const string StartUrl = "https://www.zarinpal.com/pg/StartPay/";

    internal async Task<ZarinpalSaleResult> RequestAsync(PaymentAttempt attempt, string merchantId,
        Uri callbackUrl, CancellationToken ct)
    {
        Validate(attempt, merchantId, PaymentAttemptStatus.Initiating);
        if (attempt.Authority != null || callbackUrl == null || !callbackUrl.IsAbsoluteUri ||
            callbackUrl.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(callbackUrl.UserInfo) ||
            !string.IsNullOrEmpty(callbackUrl.Fragment))
        {
            throw new InvalidOperationException("A fresh payment intent and trusted HTTPS callback are required.");
        }

        using var document = await PostAsync(RequestUrl, new
        {
            merchant_id = merchantId,
            amount = attempt.GatewayAmount,
            currency = "IRR",
            description = "Order " + attempt.OrderId.ToString(CultureInfo.InvariantCulture),
            callback_url = callbackUrl.AbsoluteUri
        }, ct);
        if (!TryReadData(document, out var data, out int status))
        {
            return new(null);
        }
        if (status != 100 || !data.TryGetProperty("authority", out var value) ||
            value.ValueKind != JsonValueKind.String || !IsSafeAuthority(value.GetString()))
        {
            return new(status);
        }

        string authority = value.GetString();
        return new(status, authority, new Uri(StartUrl + authority));
    }

    /// <summary>Verifies the stored authority and exact original rial amount, never callback amounts.</summary>
    internal async Task<ZarinpalVerificationResult> VerifyAsync(PaymentAttempt attempt, string merchantId,
        CancellationToken ct)
    {
        Validate(attempt, merchantId, PaymentAttemptStatus.Verifying);
        if (!attempt.ConfirmationStartedOnUtc.HasValue || attempt.ConfirmationObservedOnUtc.HasValue ||
            !IsSafeAuthority(attempt.Authority))
        {
            throw new InvalidOperationException("A committed verification claim and authority are required.");
        }

        using var document = await PostAsync(VerifyUrl, new
        {
            merchant_id = merchantId,
            amount = attempt.GatewayAmount,
            authority = attempt.Authority
        }, ct);
        if (!TryReadData(document, out var data, out int status))
        {
            return new(null);
        }
        if (status is not (100 or 101) || !data.TryGetProperty("ref_id", out var value))
        {
            return new(status);
        }

        string reference = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
        if (reference == null || reference.Length > 256 || !reference.All(char.IsAsciiDigit) ||
            !reference.Any(c => c != '0'))
        {
            return new(status);
        }

        // If a future contract echoes amount or authority, reject contradictory evidence.
        if (data.TryGetProperty("amount", out var amount) &&
            (amount.ValueKind != JsonValueKind.Number || !amount.TryGetInt64(out long reported) ||
                reported != attempt.GatewayAmount))
        {
            return new(status);
        }
        if (data.TryGetProperty("authority", out var authority) &&
            (authority.ValueKind != JsonValueKind.String || authority.GetString() != attempt.Authority))
        {
            return new(status);
        }

        return new(status, reference);
    }

    private async Task<JsonDocument> PostAsync<T>(string url, T payload, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(payload)
            };
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            var body = await response.Content.ReadAsByteArrayAsync(ct);
            return body.Length is > 0 and <= 65536
                ? JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 16 }) : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryReadData(JsonDocument document, out JsonElement data, out int status)
    {
        data = default;
        status = default;
        var root = document?.RootElement ?? default;
        return IsUniqueObject(root) && root.TryGetProperty("errors", out var errors) &&
            errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() == 0 &&
            root.TryGetProperty("data", out data) && IsUniqueObject(data) &&
            data.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number &&
            code.TryGetInt32(out status);
    }

    private static bool IsUniqueObject(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            return false;
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return value.EnumerateObject().All(x => names.Add(x.Name));
    }

    internal static bool IsSafeAuthority(string authority)
        => authority?.Length == 36 && authority[0] is 'A' or 'S' && authority.All(char.IsAsciiLetterOrDigit);

    private static void Validate(PaymentAttempt attempt, string merchantId, PaymentAttemptStatus status)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (attempt.Id <= 0 || attempt.ProviderSystemName != ZarinpalProvider.SystemName ||
            attempt.CurrencyCode != "IRR" || attempt.GatewayAmountUnit != PaymentAmountUnit.Rial ||
            attempt.GatewayAmount <= 0 || attempt.GatewayAmount != attempt.Amount ||
            attempt.Status != status || !attempt.HoldsOrderReservation ||
            !attempt.OriginalOrderGuid.HasValue || !attempt.OriginalCustomerId.HasValue)
        {
            throw new InvalidOperationException("Invalid persisted Zarinpal payment intent.");
        }
        if (!ZarinpalCredentialProtection.IsValidMerchantId(merchantId))
        {
            throw new ArgumentException("Invalid merchant credential.");
        }
    }
}
