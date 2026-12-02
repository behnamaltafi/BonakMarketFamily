using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

// Compare-and-set claims: the UPDATE repeats every eligibility predicate.
// No transaction is held across candidate selection or transport execution.
internal sealed class MessageClaimStore(SmartDbContext db)
{
    internal async Task<QueueClaim> ClaimOutboxAsync(ProcessingOptions options, CancellationToken ct)
    {
        DeliveryScope.EnsureClean(db);
        var due = QueueQueries.DueOutbox(db, options.PartitionOrdering, options.AutomaticRetry);
        var candidates = await due.AsNoTracking().OrderByDescending(x => x.Priority).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.AttemptCount, x.MaxAttempts }).Take(32).ToListAsync(ct);
        foreach (var candidate in candidates)
        {
            var owner = Guid.NewGuid();
            int changed = await due.Where(x => x.Id == candidate.Id && x.AttemptCount == candidate.AttemptCount)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Status, OutboxStatus.Processing)
                    .SetProperty(x => x.LockId, (Guid?)owner)
                    .SetProperty(x => x.LockedUntilUtc, x => (DateTime?)DateTime.UtcNow.AddSeconds(options.LeaseSeconds))
                    .SetProperty(x => x.LastAttemptOnUtc, x => (DateTime?)DateTime.UtcNow)
                    .SetProperty(x => x.AttemptCount, x => x.AttemptCount + 1)
                    .SetProperty(x => x.NextRetryOnUtc, (DateTime?)null), ct);
            if (changed == 1)
            {
                return new QueueClaim(candidate.Id, owner, candidate.AttemptCount + 1, candidate.MaxAttempts);
            }
        }

        return null;
    }

    internal async Task<QueueClaim> ClaimInboxAsync(ProcessingOptions options, CancellationToken ct)
    {
        DeliveryScope.EnsureClean(db);
        var due = QueueQueries.DueInbox(db, options.PartitionOrdering, options.AutomaticRetry);
        var candidates = await due.AsNoTracking().OrderByDescending(x => x.Priority).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.AttemptCount, x.MaxAttempts }).Take(32).ToListAsync(ct);
        foreach (var candidate in candidates)
        {
            var owner = Guid.NewGuid();
            int changed = await due.Where(x => x.Id == candidate.Id && x.AttemptCount == candidate.AttemptCount)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Status, InboxStatus.Processing)
                    .SetProperty(x => x.LockId, (Guid?)owner)
                    .SetProperty(x => x.LockedUntilUtc, x => (DateTime?)DateTime.UtcNow.AddSeconds(options.LeaseSeconds))
                    .SetProperty(x => x.LastAttemptOnUtc, x => (DateTime?)DateTime.UtcNow)
                    .SetProperty(x => x.AttemptCount, x => x.AttemptCount + 1)
                    .SetProperty(x => x.NextRetryOnUtc, (DateTime?)null), ct);
            if (changed == 1)
            {
                return new QueueClaim(candidate.Id, owner, candidate.AttemptCount + 1, candidate.MaxAttempts);
            }
        }

        return null;
    }

    internal Task<int> RenewOutboxAsync(QueueClaim claim, int seconds, CancellationToken ct)
        => QueueQueries.OwnedOutbox(db, claim).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.LockedUntilUtc, x => (DateTime?)DateTime.UtcNow.AddSeconds(seconds)), ct);

    internal Task<int> RenewInboxAsync(QueueClaim claim, int seconds, CancellationToken ct)
        => QueueQueries.OwnedInbox(db, claim).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.LockedUntilUtc, x => (DateTime?)DateTime.UtcNow.AddSeconds(seconds)), ct);

    internal Task<int> FailOutboxAsync(QueueClaim claim, RetryDecision decision, CancellationToken ct)
        => QueueQueries.OwnedOutbox(db, claim).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Status, decision.NextRetryOnUtc.HasValue ? OutboxStatus.RetryScheduled : OutboxStatus.DeadLetter)
            .SetProperty(x => x.NextRetryOnUtc, decision.NextRetryOnUtc)
            .SetProperty(x => x.LastError, decision.Code)
            .SetProperty(x => x.LockId, (Guid?)null)
            .SetProperty(x => x.LockedUntilUtc, (DateTime?)null), ct);

    internal Task<int> FailInboxAsync(QueueClaim claim, RetryDecision decision, CancellationToken ct)
        => QueueQueries.OwnedInbox(db, claim).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Status, decision.NextRetryOnUtc.HasValue ? InboxStatus.RetryScheduled : InboxStatus.DeadLetter)
            .SetProperty(x => x.NextRetryOnUtc, decision.NextRetryOnUtc)
            .SetProperty(x => x.LastError, decision.Code)
            .SetProperty(x => x.LockId, (Guid?)null)
            .SetProperty(x => x.LockedUntilUtc, (DateTime?)null), ct);

    // A worker can die on its final attempt. Such a row must not remain in
    // Processing forever. Recheck status/expiry in the guarded UPDATE.
    internal async Task RecoverExhaustedAsync(bool inbox, bool automaticRetry, CancellationToken ct)
    {
        DeliveryScope.EnsureClean(db);
        if (inbox)
        {
            var expired = db.Set<InboxMessage>().Where(x => x.Status == InboxStatus.Processing &&
                x.LockedUntilUtc <= DateTime.UtcNow && (!automaticRetry || x.AttemptCount >= x.MaxAttempts));
            var ids = await expired.OrderBy(x => x.Id).Select(x => x.Id).Take(100).ToArrayAsync(ct);
            await expired.Where(x => ids.Contains(x.Id)).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, InboxStatus.DeadLetter)
                .SetProperty(x => x.LastError, "lease_expired")
                .SetProperty(x => x.NextRetryOnUtc, (DateTime?)null)
                .SetProperty(x => x.LockId, (Guid?)null)
                .SetProperty(x => x.LockedUntilUtc, (DateTime?)null), ct);
        }
        else
        {
            var expired = db.Set<OutboxMessage>().Where(x => x.Status == OutboxStatus.Processing &&
                x.LockedUntilUtc <= DateTime.UtcNow && (!automaticRetry || x.AttemptCount >= x.MaxAttempts));
            var ids = await expired.OrderBy(x => x.Id).Select(x => x.Id).Take(100).ToArrayAsync(ct);
            await expired.Where(x => ids.Contains(x.Id)).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, OutboxStatus.DeadLetter)
                .SetProperty(x => x.LastError, "lease_expired")
                .SetProperty(x => x.NextRetryOnUtc, (DateTime?)null)
                .SetProperty(x => x.LockId, (Guid?)null)
                .SetProperty(x => x.LockedUntilUtc, (DateTime?)null), ct);
        }
    }
}
