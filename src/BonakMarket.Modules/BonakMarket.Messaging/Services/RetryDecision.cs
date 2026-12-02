namespace BonakMarket.Messaging.Services;

internal sealed record RetryDecision(string Code, DateTime? NextRetryOnUtc);
