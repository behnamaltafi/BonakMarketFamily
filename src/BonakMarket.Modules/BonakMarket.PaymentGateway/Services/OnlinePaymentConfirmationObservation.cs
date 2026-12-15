namespace BonakMarket.PaymentGateway.Services;

/// <summary>Wire observation plus optional amount bound by a successful authenticated provider operation.</summary>
internal sealed record OnlinePaymentConfirmationObservation(int? BankStatus, string ReferenceId = null,
    long? ReportedAmount = null, bool HasMatchingConfirmation = false, long? VerifiedGatewayAmount = null);
