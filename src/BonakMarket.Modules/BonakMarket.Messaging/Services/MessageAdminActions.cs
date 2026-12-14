using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

public sealed class MessageAdminActions(SmartDbContext db)
{
    /// <summary>Applies an operator action to at most 100 messages atomically, recording each changed row.</summary>
    public async Task<int> ChangeAsync(bool inbox, bool retry, int[] ids, int actorId, string reason, CancellationToken ct)
    {
        if (ids == null || ids.Length is < 1 or > 100 || ids.Any(x => x <= 0) || actorId <= 0 ||
            string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
        {
            throw new ArgumentException("Invalid operator request.");
        }

        if (db.ChangeTracker.HasChanges() || db.Database.CurrentTransaction != null)
            throw new InvalidOperationException("Operator changes require their own transaction.");

        reason = reason.Trim();
        var distinct = ids.Distinct().OrderBy(x => x).ToArray();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        int changed = 0;
        foreach (int id in distinct)
        {
            int? attempts = inbox
                ? await ChangeInboxAsync(id, retry, ct)
                : await ChangeOutboxAsync(id, retry, ct);

            if (!attempts.HasValue)
                continue;

            var now = DateTime.UtcNow;
            db.Set<MessageHistory>().Add(new MessageHistory
            {
                IsInbox = inbox, MessageRowId = id, AttemptNumber = attempts.Value,
                Action = retry ? "manual_retry" : "manual_cancel",
                Outcome = "accepted", ActorCustomerId = actorId, Reason = reason,
                StartedOnUtc = now, FinishedOnUtc = now
            });
            changed++;
        }

        if (changed > 0 && await db.SaveChangesAsync(ct) != changed)
            throw new InvalidOperationException("The operator audit was not saved.");

        await tx.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return changed;
    }

    private async Task<int?> ChangeInboxAsync(int id, bool retry, CancellationToken ct)
    {
        var query = db.Set<InboxMessage>().Where(x => x.Id == id && x.RedactedOnUtc == null);
        query = retry
            ? query.Where(x => (x.Status == InboxStatus.DeadLetter || x.Status == InboxStatus.RetryScheduled) && x.AttemptCount < 1000)
            : query.Where(x => x.Status == InboxStatus.Received || x.Status == InboxStatus.RetryScheduled || x.Status == InboxStatus.DeadLetter);
        int updated = await query.ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Status, retry ? InboxStatus.Received : InboxStatus.Cancelled)
            .SetProperty(x => x.ManualAttemptsGranted, x => retry && x.AttemptCount >= x.MaxAttempts + x.ManualAttemptsGranted ? x.ManualAttemptsGranted + 1 : x.ManualAttemptsGranted)
            .SetProperty(x => x.CancelledOnUtc, x => retry ? x.CancelledOnUtc : (DateTime?)DateTime.UtcNow)
            .SetProperty(x => x.NextRetryOnUtc, (DateTime?)null)
            .SetProperty(x => x.LockId, (Guid?)null)
            .SetProperty(x => x.LockedUntilUtc, (DateTime?)null), ct);
        return updated == 1 ? await db.Set<InboxMessage>().Where(x => x.Id == id).Select(x => (int?)x.AttemptCount).SingleAsync(ct) : null;
    }

    private async Task<int?> ChangeOutboxAsync(int id, bool retry, CancellationToken ct)
    {
        var query = db.Set<OutboxMessage>().Where(x => x.Id == id && x.RedactedOnUtc == null);
        query = retry
            ? query.Where(x => (x.Status == OutboxStatus.DeadLetter || x.Status == OutboxStatus.RetryScheduled) && x.AttemptCount < 1000)
            : query.Where(x => x.Status == OutboxStatus.Pending || x.Status == OutboxStatus.RetryScheduled ||
                x.Status == OutboxStatus.DeadLetter || (x.Status == OutboxStatus.RequiresReview &&
                    (x.Destination == MessageDestinations.OrderSms || x.Destination == MessageDestinations.StockSms) &&
                    x.LockedUntilUtc <= DateTime.UtcNow));
        int updated = await query.ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Status, retry ? OutboxStatus.Pending : OutboxStatus.Cancelled)
            .SetProperty(x => x.ManualAttemptsGranted, x => retry && x.AttemptCount >= x.MaxAttempts + x.ManualAttemptsGranted ? x.ManualAttemptsGranted + 1 : x.ManualAttemptsGranted)
            .SetProperty(x => x.CancelledOnUtc, x => retry ? x.CancelledOnUtc : (DateTime?)DateTime.UtcNow)
            .SetProperty(x => x.NextRetryOnUtc, (DateTime?)null)
            .SetProperty(x => x.LockId, (Guid?)null)
            .SetProperty(x => x.LockedUntilUtc, (DateTime?)null), ct);
        if (updated != 1)
        {
            return null;
        }

        var row = await db.Set<OutboxMessage>().Where(x => x.Id == id)
            .Select(x => new { x.AttemptCount, x.Destination }).SingleAsync(ct);
        if (!retry && row.Destination == MessageDestinations.StockSms)
        {
            // Explicit operator cancellation is terminal; never re-enqueue the
            // same request on the next stock pass.
            var message = await db.Set<OutboxMessage>().AsNoTracking().SingleAsync(x => x.Id == id, ct);
            var intent = StockSmsIntent.Read(message);
            if (intent != null)
            {
                await intent.Match(db).ExecuteDeleteAsync(ct);
            }
        }

        return row.AttemptCount;
    }
}
