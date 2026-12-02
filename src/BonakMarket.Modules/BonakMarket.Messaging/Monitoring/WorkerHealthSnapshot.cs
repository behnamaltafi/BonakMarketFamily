namespace BonakMarket.Messaging.Monitoring;

internal sealed record WorkerHealthSnapshot(string State, DateTime? LastActivityUtc, DateTime? LastSuccessfulTickUtc);
