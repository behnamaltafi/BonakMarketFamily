namespace BonakMarket.Messaging.Models;

/// <summary>Scheduler status without exception text, machine identifiers or customer data.</summary>
public sealed record NotificationTaskStatusModel(string NameKey, string State,
    DateTime? LastStartedUtc, DateTime? LastFinishedUtc, DateTime? NextRunUtc);
