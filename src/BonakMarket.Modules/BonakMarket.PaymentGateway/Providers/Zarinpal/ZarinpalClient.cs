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
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.PaymentGateway.Providers.Zarinpal;

/// <summary>Provisional v4 transport. Only a durable, exclusive intent may call the PSP.</summary>
internal sealed class ZarinpalClient(HttpClient http)
{
    private const string RequestUrl = "https://api.zarinpal.com/pg/v4/payment/request.json";
    private const string VerifyUrl = "https://api.zarinpal.com/pg/v4/payment/verify.json";
    private const string InquiryUrl = "https://payment.zarinpal.com/pg/v4/payment/inquiry.json";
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

        return await VerifyCoreAsync(attempt, merchantId, ct);
    }

    /// <summary>Read-only status of the stored authority; never evidence of verified amount.</summary>
    internal async Task<string> InquiryAsync(PaymentAttempt attempt, string merchantId, CancellationToken ct)
    {
        ValidateRecovery(attempt, merchantId);
        using var document = await PostAsync(InquiryUrl, new
        {
            merchant_id = merchantId,
            authority = attempt.Authority
        }, ct);
        if (!TryReadData(document, out var data, out int code) || code != 100 ||
            !data.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.String ||
            (data.TryGetProperty("authority", out var authority) &&
                (authority.ValueKind != JsonValueKind.String || authority.GetString() != attempt.Authority)))
        {
            return null;
        }

        string value = status.GetString();
        return value is "VERIFIED" or "PAID" or "IN_BANK" or "FAILED" or "REVERSED" ? value : null;
    }

    /// <summary>Repeats verification only for a prior durable claim and a server-confirmed VERIFIED status.</summary>
    internal async Task<ZarinpalVerificationResult> RecoverVerifiedAsync(PaymentAttempt attempt, string merchantId,
        CancellationToken ct)
    {
        ValidateRecovery(attempt, merchantId);
        if (!attempt.ConfirmationStartedOnUtc.HasValue)
        {
            throw new InvalidOperationException("An earlier confirmation claim is required.");
        }

        if (await InquiryAsync(attempt, merchantId, ct) != "VERIFIED")
        {
            return new(null);
        }
        var result = await VerifyCoreAsync(attempt, merchantId, ct);
        return result.Status == 101 ? result : new(result.Status);
    }

    private static void ValidateRecovery(PaymentAttempt attempt, string merchantId)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (attempt.Status is not (PaymentAttemptStatus.AwaitingPayment or PaymentAttemptStatus.Verifying or PaymentAttemptStatus.Unknown) ||
            !IsSafeAuthority(attempt.Authority))
        {
            throw new InvalidOperationException("Recovery requires an unresolved stored authority.");
        }
        Validate(attempt, merchantId, attempt.Status);
    }

    private async Task<ZarinpalVerificationResult> VerifyCoreAsync(PaymentAttempt attempt, string merchantId, CancellationToken ct)
    {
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
            return await BankResponseReader.ReadJsonAsync(response, ct);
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
        if (!OnlinePaymentPolicy.IsValidGatewayAttempt(attempt, ZarinpalProvider.SystemName, status) ||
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
