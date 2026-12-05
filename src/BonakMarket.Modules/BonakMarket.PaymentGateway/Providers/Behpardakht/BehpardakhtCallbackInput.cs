using System;
using System.Globalization;
using System.Collections.Generic;
using Microsoft.Extensions.Primitives;
using BonakMarket.PaymentGateway.Services;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Providers.Behpardakht;

/// <summary>Untrusted correlation fields; successful callback is never evidence of payment.</summary>
internal sealed record BehpardakhtCallbackInput(string RefId, string ResCode, string SaleOrderId, string SaleReferenceId)
{
    internal static bool TryParse(IEnumerable<KeyValuePair<string, StringValues>> fields,
        out BehpardakhtCallbackInput input)
    {
        input = null;
        if (!PaymentCallbackFields.TryRead(fields, ["RefId", "ResCode", "SaleOrderId", "SaleReferenceId"], out var values) ||
            !BehpardakhtClient.IsSafeRefId(values["RefId"]) ||
            !int.TryParse(values["ResCode"], NumberStyles.None, CultureInfo.InvariantCulture, out _) ||
            !long.TryParse(values["SaleOrderId"], NumberStyles.None, CultureInfo.InvariantCulture, out long orderId) ||
            orderId <= 0 || !long.TryParse(values["SaleReferenceId"], NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            return false;
        }
        input = new(values["RefId"], values["ResCode"], values["SaleOrderId"], values["SaleReferenceId"]);
        return true;
    }

    internal bool TryMatch(PaymentAttempt attempt, out long reference)
    {
        reference = 0;
        return MatchesIdentity(attempt) && attempt.HoldsOrderReservation && ResCode == "0" &&
            SaleReferenceId?.Length <= 19 &&
            long.TryParse(SaleReferenceId, NumberStyles.None, CultureInfo.InvariantCulture, out reference) &&
            reference > 0;
    }

    internal bool IsUnsuccessfulReturn(PaymentAttempt attempt)
        => MatchesIdentity(attempt) && int.TryParse(ResCode, NumberStyles.None, CultureInfo.InvariantCulture, out int code) && code != 0;

    private bool MatchesIdentity(PaymentAttempt attempt)
        => attempt != null && attempt.ProviderSystemName == BehpardakhtProvider.SystemName && attempt.Id > 0 &&
            BehpardakhtClient.IsSafeRefId(RefId) && string.Equals(RefId, attempt.Authority, StringComparison.Ordinal) &&
            string.Equals(SaleOrderId, attempt.Id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
}
