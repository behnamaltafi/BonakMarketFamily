using System;
using System.Collections.Generic;
using Microsoft.Extensions.Primitives;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.PaymentGateway.Providers.Zarinpal;

/// <summary>Untrusted browser return; OK never proves that money moved.</summary>
internal sealed record ZarinpalCallbackInput(string Authority, string Status)
{
    internal static bool TryParse(IEnumerable<KeyValuePair<string, StringValues>> fields,
        out ZarinpalCallbackInput input)
    {
        input = null;
        if (!PaymentCallbackFields.TryRead(fields, ["Authority", "Status"], out var values) ||
            !ZarinpalClient.IsSafeAuthority(values["Authority"]) ||
            values["Status"] is not ("OK" or "NOK"))
        {
            return false;
        }
        input = new(values["Authority"], values["Status"]);
        return true;
    }

    internal bool TryMatch(PaymentAttempt attempt) => Status == "OK" && MatchesIdentity(attempt);

    // NOK is only a browser observation. Do not release or change the payment.
    internal bool IsUnsuccessfulReturn(PaymentAttempt attempt) => Status == "NOK" && MatchesIdentity(attempt);

    private bool MatchesIdentity(PaymentAttempt attempt)
        => attempt != null && attempt.ProviderSystemName == ZarinpalProvider.SystemName &&
            ZarinpalClient.IsSafeAuthority(Authority) &&
            string.Equals(Authority, attempt.Authority, StringComparison.Ordinal);
}
