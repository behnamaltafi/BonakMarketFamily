namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>Read-only correlated observation. Even an exact amount is not proof of settlement.</summary>
internal sealed record PardakhtNovinInquiryResult(int? BankStatus, long? ReportedAmount, bool MatchesAmount);
