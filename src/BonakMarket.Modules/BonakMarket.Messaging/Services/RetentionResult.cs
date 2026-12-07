namespace BonakMarket.Messaging.Services;

internal sealed record RetentionResult(int OutboxRedacted, int InboxRedacted, int HistoryDeleted);
