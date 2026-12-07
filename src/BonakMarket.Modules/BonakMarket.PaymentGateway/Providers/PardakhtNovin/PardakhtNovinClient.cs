using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>Provisional REST wire adapter. Call only after a committed, exclusive payment intent.</summary>
internal sealed class PardakhtNovinClient(HttpClient http)
{
    private const string NormalSaleUrl = "https://pna.shaparak.ir/mhipg/api/Payment/NormalSale";
    private const string ConfirmUrl = "https://pna.shaparak.ir/mhipg/api/Payment/confirm";
    internal const string PaymentUrl = "https://pna.shaparak.ir/mhui/home/index/";
    private static readonly JsonSerializerOptions WireOptions = new()
    {
        PropertyNamingPolicy = null
    };

    /// <summary>Requests a token for the exact persisted amount. No automatic retries.</summary>
    internal async Task<PardakhtNovinSaleResult> RequestAsync(PaymentAttempt attempt, string corporationPin,
        Uri callbackUrl, CancellationToken cancellationToken)
    {
        ValidateAttempt(attempt, corporationPin, PaymentAttemptStatus.Initiating);
        if (attempt.Authority != null)
        {
            throw new InvalidOperationException("An existing authority cannot be replaced.");
        }
        if (callbackUrl == null || !callbackUrl.IsAbsoluteUri ||
            callbackUrl.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(callbackUrl.UserInfo) ||
            !string.IsNullOrEmpty(callbackUrl.Fragment))
        {
            throw new ArgumentException("A trusted HTTPS callback is required.", nameof(callbackUrl));
        }

        // The public REST sample uses a numeric invoice identifier encoded as a string.
        // Persisted identity is stable across retries; production must confirm PSP limits
        // and exclusive merchant invoice namespace before enabling this mapping.
        var payload = new
        {
            CorporationPin = corporationPin,
            Amount = attempt.GatewayAmount,
            OrderId = attempt.Id.ToString(CultureInfo.InvariantCulture),
            CallBackUrl = callbackUrl.AbsoluteUri,
            AdditionalData = "Order " + attempt.OrderId.ToString(CultureInfo.InvariantCulture)
        };

        using var document = await PostAsync(NormalSaleUrl, payload, cancellationToken);
        var root = document?.RootElement ?? default;
        if (!IsUnambiguousObject(root) || !TryReadStatus(root, out int status))
        {
            return new(null);
        }
        if (status != 0 || !TryReadIdentifier(root, "token", out string token) || !IsSafeToken(token))
        {
            return new(status);
        }

        return new(status, token, new Uri(PaymentUrl + Uri.EscapeDataString(token)));
    }

    /// <summary>Confirms the stored token, never a token supplied by an anonymous callback.</summary>
    internal async Task<PardakhtNovinConfirmationResult> ConfirmAsync(PaymentAttempt attempt, string corporationPin,
        CancellationToken cancellationToken)
    {
        ValidateAttempt(attempt, corporationPin, PaymentAttemptStatus.Verifying);
        if (!IsSafeToken(attempt.Authority))
        {
            throw new InvalidOperationException("A stored payment token is required.");
        }

        var payload = new { CorporationPin = corporationPin, Token = attempt.Authority };
        using var document = await PostAsync(ConfirmUrl, payload, cancellationToken);
        var root = document?.RootElement ?? default;
        if (!IsUnambiguousObject(root) || !TryReadStatus(root, out int status))
        {
            return new(null);
        }
        if (status is not (0 or 2) ||
            !TryReadIdentifier(root, "token", out string token) ||
            !string.Equals(token, attempt.Authority, StringComparison.Ordinal) ||
            !TryReadIdentifier(root, "rrn", out string rrn) || !IsPositiveNumericReference(rrn))
        {
            return new(status);
        }

        // The available example does not prove amount/settlement binding. Even a matching
        // status/token/RRN is only an observation. Never synthesize a bank amount from the order.
        long? amount = null;
        if (TryReadIdentifier(root, "amount", out string reported))
        {
            if (!long.TryParse(reported, NumberStyles.None, CultureInfo.InvariantCulture, out long value) ||
                value <= 0)
            {
                return new(status);
            }
            amount = value;
        }
        else if (TryGetField(root, "amount", out _))
        {
            return new(status);
        }

        return new(status, rrn, amount, matchesRequest: !amount.HasValue || amount.Value == attempt.GatewayAmount);
    }

    private async Task<JsonDocument> PostAsync<T>(string endpoint, T payload, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(endpoint, payload, WireOptions, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            if (body.Length == 0 || body.Length > 65536)
            {
                return null;
            }

            return JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 16 });
        }
        catch (HttpRequestException)
        {
            // The request may have been accepted. Do not retry or report a definitive failure.
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void ValidateAttempt(PaymentAttempt attempt, string corporationPin, PaymentAttemptStatus status)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (attempt.Id <= 0 || attempt.ProviderSystemName != PardakhtNovinProvider.SystemName ||
            attempt.CurrencyCode != "IRR" || attempt.GatewayAmountUnit != PaymentAmountUnit.Rial ||
            attempt.GatewayAmount <= 0 || attempt.GatewayAmount != attempt.Amount ||
            attempt.Status != status || !attempt.HoldsOrderReservation)
        {
            throw new InvalidOperationException("Invalid persisted PNA payment intent.");
        }

        if (string.IsNullOrWhiteSpace(corporationPin) || corporationPin.Length > 1024)
        {
            throw new ArgumentException("PNA merchant credential is missing or invalid.");
        }
    }

    private static bool IsUnambiguousObject(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return false;
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in root.EnumerateObject())
        {
            if (!names.Add(field.Name) || field.Name.Equals("errors", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return true;
    }

    private static bool TryGetField(JsonElement root, string name, out JsonElement value)
    {
        foreach (var field in root.EnumerateObject())
        {
            if (string.Equals(field.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = field.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private static bool TryReadStatus(JsonElement root, out int status)
    {
        status = default;
        return TryReadIdentifier(root, "status", out string value) &&
            int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out status);
    }

    private static bool TryReadIdentifier(JsonElement root, string name, out string value)
    {
        value = null;
        if (!TryGetField(root, name, out var field))
        {
            return false;
        }
        value = field.ValueKind switch
        {
            JsonValueKind.String => field.GetString(),
            JsonValueKind.Number => field.GetRawText(),
            _ => null
        };
        return !string.IsNullOrWhiteSpace(value) && value.Length <= 256;
    }

    internal static bool IsSafeToken(string token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 256 || token is "." or "..")
        {
            return false;
        }
        foreach (char c in token)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '~' or '+' or '='))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsPositiveNumericReference(string reference)
    {
        bool nonZero = false;
        foreach (char c in reference)
        {
            if (!char.IsAsciiDigit(c))
            {
                return false;
            }
            nonZero |= c != '0';
        }
        return nonZero;
    }
}
