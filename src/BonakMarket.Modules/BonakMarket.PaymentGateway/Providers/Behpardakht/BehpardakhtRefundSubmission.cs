namespace BonakMarket.PaymentGateway.Providers.Behpardakht;

/// <summary>Initial PSP submission result; acceptance is not final refund completion.</summary>
internal sealed record BehpardakhtRefundSubmission(int? BankStatus, string TrackingReference)
{
    internal bool AcceptedPending => BankStatus == 0 && TrackingReference != null;
}
