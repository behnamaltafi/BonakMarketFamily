namespace BonakMarket.Messaging.Services;

internal sealed record QueueClaim(int Id, Guid LockId, int AttemptCount, int MaxAttempts);
