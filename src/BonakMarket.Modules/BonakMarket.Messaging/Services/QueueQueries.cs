using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

// DateTime.UtcNow is translated by SQL Server, so all workers use database UTC
// for lease eligibility. Partition ordering uses persisted row IDs, not event time.
internal static class QueueQueries
{
    internal static IQueryable<OutboxMessage> DueOutbox(SmartDbContext db, bool ordered, bool automaticRetry = true)
    {
        var all = db.Set<OutboxMessage>();
        var due = all.Where(x => x.RedactedOnUtc == null && x.AttemptCount < x.MaxAttempts + x.ManualAttemptsGranted &&
            ((x.Status == OutboxStatus.Pending && x.AvailableOnUtc <= DateTime.UtcNow) ||
             (automaticRetry && x.Status == OutboxStatus.RetryScheduled && x.NextRetryOnUtc <= DateTime.UtcNow) ||
             (automaticRetry && x.Status == OutboxStatus.Processing && x.LockedUntilUtc <= DateTime.UtcNow)));

        if (ordered)
        {
            due = due.Where(x => x.PartitionKey == null || !all.Any(p => p.Id < x.Id &&
                p.PartitionKey == x.PartitionKey && (p.StoreId == x.StoreId || (p.StoreId == null && x.StoreId == null)) &&
                p.Destination == x.Destination &&
                p.Status != OutboxStatus.Published && p.Status != OutboxStatus.Cancelled));
        }

        return due;
    }

    internal static IQueryable<InboxMessage> DueInbox(SmartDbContext db, bool ordered, bool automaticRetry = true)
    {
        var all = db.Set<InboxMessage>();
        var due = all.Where(x => x.RedactedOnUtc == null && x.AttemptCount < x.MaxAttempts + x.ManualAttemptsGranted &&
            ((x.Status == InboxStatus.Received && x.AvailableOnUtc <= DateTime.UtcNow) ||
             (automaticRetry && x.Status == InboxStatus.RetryScheduled && x.NextRetryOnUtc <= DateTime.UtcNow) ||
             (automaticRetry && x.Status == InboxStatus.Processing && x.LockedUntilUtc <= DateTime.UtcNow)));

        if (ordered)
        {
            due = due.Where(x => x.PartitionKey == null || !all.Any(p => p.Id < x.Id &&
                p.PartitionKey == x.PartitionKey && (p.StoreId == x.StoreId || (p.StoreId == null && x.StoreId == null)) &&
                p.ConsumerName == x.ConsumerName &&
                p.Status != InboxStatus.Processed && p.Status != InboxStatus.Cancelled));
        }

        return due;
    }

    internal static IQueryable<OutboxMessage> OwnedOutbox(SmartDbContext db, QueueClaim claim)
        => OwnedOutbox(db, claim.Id, claim.LockId);

    internal static IQueryable<OutboxMessage> OwnedOutbox(SmartDbContext db, int id, Guid lockId)
        => db.Set<OutboxMessage>().Where(x => x.Id == id && x.RedactedOnUtc == null &&
            x.Status == OutboxStatus.Processing && x.LockId == lockId &&
            x.LockedUntilUtc > DateTime.UtcNow);

    internal static IQueryable<InboxMessage> OwnedInbox(SmartDbContext db, QueueClaim claim)
        => db.Set<InboxMessage>().Where(x => x.Id == claim.Id && x.RedactedOnUtc == null &&
            x.Status == InboxStatus.Processing && x.LockId == claim.LockId &&
            x.LockedUntilUtc > DateTime.UtcNow);
}
