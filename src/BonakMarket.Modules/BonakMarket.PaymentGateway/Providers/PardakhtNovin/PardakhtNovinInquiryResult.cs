namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>Read-only correlated observation. Even an exact amount is not proof of settlement.</summary>
public sealed record PardakhtNovinInquiryResult(int? BankStatus, long? ReportedAmount, bool MatchesAmount,
    string ReferenceId = null)
{
    internal bool HasConfirmedEvidence => BankStatus == 2 && MatchesAmount && ReferenceId != null;
}
