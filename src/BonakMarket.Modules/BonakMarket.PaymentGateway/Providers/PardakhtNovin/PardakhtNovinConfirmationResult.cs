namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>Provisional bank observation; never sufficient to settle a native order.</summary>
internal sealed class PardakhtNovinConfirmationResult(int? bankStatus, string referenceId = null,
    long? reportedAmount = null, bool matchesRequest = false)
{
    public int? BankStatus { get; } = bankStatus;
    public string ReferenceId { get; } = referenceId;
    public long? ReportedAmount { get; } = reportedAmount;
    public bool HasMatchingConfirmation => matchesRequest && (BankStatus is 0 or 2) && ReferenceId != null;
}
