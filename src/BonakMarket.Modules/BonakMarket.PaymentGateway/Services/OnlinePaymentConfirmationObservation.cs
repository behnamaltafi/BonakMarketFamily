namespace BonakMarket.PaymentGateway.Services;

/// <summary>Wire observation only, never authoritative evidence of final money settlement.</summary>
internal sealed record OnlinePaymentConfirmationObservation(int? BankStatus, string ReferenceId = null,
    long? ReportedAmount = null, bool HasMatchingConfirmation = false);
