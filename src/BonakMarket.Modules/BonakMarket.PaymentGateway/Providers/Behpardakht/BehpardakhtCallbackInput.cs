using System;
using System.Globalization;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Providers.Behpardakht;

/// <summary>Untrusted correlation fields; successful callback is never evidence of payment.</summary>
internal sealed record BehpardakhtCallbackInput(string RefId, string ResCode, string SaleOrderId, string SaleReferenceId)
{
    internal bool TryMatch(PaymentAttempt attempt, out long reference)
    {
        reference = 0;
        return attempt != null && attempt.ProviderSystemName == BehpardakhtProvider.SystemName &&
            attempt.Id > 0 && attempt.HoldsOrderReservation && ResCode == "0" &&
            BehpardakhtClient.IsSafeRefId(RefId) &&
            string.Equals(RefId, attempt.Authority, StringComparison.Ordinal) &&
            string.Equals(SaleOrderId, attempt.Id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) &&
            SaleReferenceId?.Length <= 19 &&
            long.TryParse(SaleReferenceId, NumberStyles.None, CultureInfo.InvariantCulture, out reference) &&
            reference > 0;
    }
}
