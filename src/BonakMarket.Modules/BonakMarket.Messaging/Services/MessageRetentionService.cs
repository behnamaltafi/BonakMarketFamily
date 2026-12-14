using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Data.Caching;
using BonakMarket.Messaging.Configuration;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

// Keep terminal rows as compact tombstones. Removing their unique keys would
// allow a delayed redelivery or producer retry to create a fresh business effect.
public sealed class MessageRetentionService(SmartDbContext db)
{
    internal async Task<RetentionResult> RunAsync(MessagingSettings settings, CancellationToken ct)
    {
        if (!settings.CleanupEnabled)
            return new RetentionResult(0, 0, 0);

        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" ||
            db.Database.CurrentTransaction != null || db.ChangeTracker.HasChanges() ||
            System.Transactions.Transaction.Current != null)
            throw new InvalidOperationException("Retention requires an independent SQL Server operation.");
        int batch = Math.Clamp(settings.CleanupBatchSize, 1, 500);
        var now = DateTime.UtcNow;
        var completed = now.AddDays(-Math.Clamp(settings.CompletedRetentionDays, 1, 3650));
        var cancelled = now.AddDays(-Math.Clamp(settings.CancelledRetentionDays, 1, 3650));
        var historyCutoff = now.AddDays(-Math.Clamp(settings.AttemptHistoryRetentionDays, 1, 3650));

        int outgoing = await RedactOutboxAsync(completed, cancelled, now, batch, ct);
        int incoming = await RedactInboxAsync(completed, cancelled, now, batch, ct);

        // Preserve manual actions and all unresolved-message diagnostics.
        var history = db.Set<MessageHistory>().Where(x => x.Action == "attempt" &&
            x.FinishedOnUtc < historyCutoff &&
            (x.IsInbox
                ? db.Set<InboxMessage>().Any(m => m.Id == x.MessageRowId && m.RedactedOnUtc != null)
                : db.Set<OutboxMessage>().Any(m => m.Id == x.MessageRowId && m.RedactedOnUtc != null)));
        var historyIds = await history.OrderBy(x => x.Id).Select(x => x.Id).Take(batch).ToArrayAsync(ct);
        int deleted = await history.Where(x => historyIds.Contains(x.Id)).ExecuteDeleteAsync(ct);

        return new RetentionResult(outgoing, incoming, deleted);
    }

    // Saved-list history is not an outbox tombstone. Only old, read records from
    // superseded observation revisions can be removed. Never affect other kinds.
    internal async Task<int> CleanupSavedListHistoryAsync(MessagingSettings settings, CancellationToken ct)
    {
        if (!settings.CleanupEnabled || !settings.ListNotificationCleanupEnabled)
            return 0;

        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" ||
            db.Database.CurrentTransaction != null || db.ChangeTracker.HasChanges() ||
            System.Transactions.Transaction.Current != null)
            throw new InvalidOperationException("Notification retention requires an independent SQL Server operation.");

        int batch = Math.Clamp(settings.CleanupBatchSize, 1, 500);
        var cutoff = DateTime.UtcNow.AddDays(-Math.Clamp(settings.ListNotificationRetentionDays, 30, 3650));
        var expired = ShoppingListNotificationThrottle.History(db.CustomerNotifications.AsNoTracking().AsNoCaching())
            .Where(x => x.CreatedOnUtc < cutoff && x.ReadOnUtc.HasValue && x.ReadOnUtc < cutoff &&
                !db.ShoppingListObservations.Any(o => o.ShoppingListItemId == x.ShoppingListItemId &&
                    o.Revision == x.ShoppingListObservationRevision));
        var ids = await expired.OrderBy(x => x.Id).Select(x => x.Id).Take(batch).ToArrayAsync(ct);
        if (ids.Length == 0)
            return 0;
        // Repeat the full predicate in the DELETE; avoid removing a newly changed record.
        return await expired.Where(x => ids.Contains(x.Id)).ExecuteDeleteAsync(ct);
    }

    private async Task<int> RedactOutboxAsync(DateTime completed, DateTime cancelled, DateTime now, int batch, CancellationToken ct)
    {
        var outbox = db.Set<OutboxMessage>().Where(x => x.RedactedOnUtc == null &&
            ((x.Status == OutboxStatus.Published && x.PublishedOnUtc < completed) ||
             (x.Status == OutboxStatus.Cancelled && x.CancelledOnUtc < cancelled)));

        int outgoing = 0;
        var outboxIds = await outbox.OrderBy(x => x.Id).Select(x => x.Id).Take(batch).ToArrayAsync(ct);
        foreach (int id in outboxIds)
        {
            var row = await outbox.AsNoTracking().Where(x => x.Id == id)
                .Select(x => new { x.Payload, x.Headers }).SingleOrDefaultAsync(ct);
            if (row == null)
                continue;

            string fingerprint = MessageContentFingerprint.Compute(row.Payload, row.Headers);
            outgoing += await outbox.Where(x => x.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.ContentFingerprint, fingerprint)
                .SetProperty(x => x.Payload, "{}")
                .SetProperty(x => x.Headers, (string)null)
                .SetProperty(x => x.LastError, (string)null)
                .SetProperty(x => x.RedactedOnUtc, (DateTime?)now), ct);
        }

        return outgoing;
    }

    private async Task<int> RedactInboxAsync(DateTime completed, DateTime cancelled, DateTime now, int batch, CancellationToken ct)
    {
        var inbox = db.Set<InboxMessage>().Where(x => x.RedactedOnUtc == null &&
            ((x.Status == InboxStatus.Processed && x.ProcessedOnUtc < completed) ||
             (x.Status == InboxStatus.Cancelled && x.CancelledOnUtc < cancelled)));

        int incoming = 0;
        var inboxIds = await inbox.OrderBy(x => x.Id).Select(x => x.Id).Take(batch).ToArrayAsync(ct);
        foreach (int id in inboxIds)
        {
            var row = await inbox.AsNoTracking().Where(x => x.Id == id)
                .Select(x => new { x.Payload, x.Headers }).SingleOrDefaultAsync(ct);
            if (row == null)
                continue;

            string fingerprint = MessageContentFingerprint.Compute(row.Payload, row.Headers);
            incoming += await inbox.Where(x => x.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.ContentFingerprint, fingerprint)
                .SetProperty(x => x.Payload, "{}")
                .SetProperty(x => x.Headers, (string)null)
                .SetProperty(x => x.LastError, (string)null)
                .SetProperty(x => x.RedactedOnUtc, (DateTime?)now), ct);
        }

        return incoming;
    }
}
