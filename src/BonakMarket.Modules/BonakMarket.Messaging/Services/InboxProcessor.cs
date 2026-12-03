using System.Data;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

// Local handlers only. The row fence is acquired before invoking the handler
// and is held in the same SQL transaction as business writes and outgoing messages.
internal sealed class InboxProcessor(SmartDbContext db, InboxHandlerExecutor executor, MessageClaimStore claims)
{
    internal async Task<bool> ProcessAsync(QueueClaim claim, ProcessingOptions options, CancellationToken ct)
    {
        DeliveryScope.EnsureClean(db);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            if (await claims.RenewInboxAsync(claim, options.LeaseSeconds, ct) != 1)
            {
                return false;
            }

            var message = await QueueQueries.OwnedInbox(db, claim).AsNoTracking().SingleOrDefaultAsync(ct);
            if (message == null)
            {
                return false;
            }

            await executor.InvokeAsync(message, ct);
            ct.ThrowIfCancellationRequested();

            // Handlers can stage additional business data and outbox rows.
            await db.SaveChangesAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (db.ChangeTracker.HasChanges())
            {
                throw new InvalidOperationException("Handler changes were not persisted in the processing transaction.");
            }

            int updated = await QueueQueries.OwnedInbox(db, claim).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, InboxStatus.Processed)
                .SetProperty(x => x.ProcessedOnUtc, x => (DateTime?)DateTime.UtcNow)
                .SetProperty(x => x.LastError, (string)null)
                .SetProperty(x => x.NextRetryOnUtc, (DateTime?)null)
                .SetProperty(x => x.LockId, (Guid?)null)
                .SetProperty(x => x.LockedUntilUtc, (DateTime?)null), ct);
            if (updated != 1)
            {
                return false;
            }

            ct.ThrowIfCancellationRequested();
            await MessageHistoryStore.FinishAsync(db, true, claim.Id, claim.LockId, "processed", null, ct);
            await transaction.CommitAsync(ct);
            return true;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }
}
