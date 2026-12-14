using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

// An external provider cannot participate in the database transaction. Commit the
// no-retry fence before making the call. A crash after the fence needs review,
// even when the provider may never have received a request.
internal sealed class SmsDispatchFence(SmartDbContext db)
{
    internal const string UnknownOutcome = "sms_outcome_unknown";
    internal const string ReviewOutcome = "sms_requires_review";

    internal async Task<bool> BeginAsync(int id, Guid owner, CancellationToken ct,
        string destination = MessageDestinations.OrderSms, Func<CancellationToken, Task<bool>> consume = null)
    {
        DeliveryScope.EnsureClean(db);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        int changed = await Owned(id, owner, destination).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Status, OutboxStatus.RequiresReview)
            .SetProperty(x => x.LastError, UnknownOutcome)
            .SetProperty(x => x.NextRetryOnUtc, (DateTime?)null), ct);
        if (changed != 1)
        {
            return false;
        }

        if (consume != null && !await consume(ct))
        {
            // Disposing the uncommitted transaction restores the Processing
            // claim; the caller can then safely record a suppressed disposition.
            return false;
        }

        if (await MessageHistoryStore.FinishAsync(db, false, id, owner, ReviewOutcome, UnknownOutcome, ct) != 1)
        {
            throw new InvalidOperationException("Missing SMS attempt journal.");
        }

        await tx.CommitAsync(ct);
        return true;
    }

    internal async Task<bool> AcceptAsync(int id, Guid owner, CancellationToken ct,
        string destination = MessageDestinations.OrderSms)
    {
        DeliveryScope.EnsureClean(db);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        int changed = await db.Set<OutboxMessage>().Where(x => x.Id == id &&
            x.Destination == destination && x.RedactedOnUtc == null &&
            x.Status == OutboxStatus.RequiresReview && x.LockId == owner &&
            x.LastError == UnknownOutcome)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, OutboxStatus.Published)
                .SetProperty(x => x.PublishedOnUtc, (DateTime?)DateTime.UtcNow)
                .SetProperty(x => x.LastError, (string)null)
                .SetProperty(x => x.LockId, (Guid?)null)
                .SetProperty(x => x.LockedUntilUtc, (DateTime?)null), ct);
        if (changed != 1)
        {
            return false;
        }

        // The fence already closed the original attempt. Update that exact journal
        // row atomically; provider acceptance does not mean handset delivery.
        int journal = await db.Set<MessageHistory>().Where(x => !x.IsInbox &&
            x.MessageRowId == id && x.LockId == owner && x.Action == "attempt" &&
            x.Outcome == ReviewOutcome)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Outcome, "sms_accepted")
                .SetProperty(x => x.ErrorCode, (string)null)
                .SetProperty(x => x.FinishedOnUtc, (DateTime?)DateTime.UtcNow), ct);
        if (journal != 1)
        {
            throw new InvalidOperationException("Missing fenced SMS attempt journal.");
        }

        await tx.CommitAsync(ct);
        return true;
    }

    internal async Task<bool> SuppressAsync(int id, Guid owner, string code, CancellationToken ct,
        string destination = MessageDestinations.OrderSms, Func<CancellationToken, Task> settle = null)
    {
        DeliveryScope.EnsureClean(db);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        int changed = await Owned(id, owner, destination).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Status, OutboxStatus.Cancelled)
            .SetProperty(x => x.CancelledOnUtc, (DateTime?)DateTime.UtcNow)
            .SetProperty(x => x.LastError, code)
            .SetProperty(x => x.LockId, (Guid?)null)
            .SetProperty(x => x.LockedUntilUtc, (DateTime?)null)
            .SetProperty(x => x.NextRetryOnUtc, (DateTime?)null), ct);
        if (changed != 1)
        {
            return false;
        }

        if (settle != null)
        {
            await settle(ct);
        }

        if (await MessageHistoryStore.FinishAsync(db, false, id, owner, "sms_suppressed", code, ct) != 1)
        {
            throw new InvalidOperationException("Missing SMS attempt journal.");
        }

        await tx.CommitAsync(ct);
        return true;
    }

    private IQueryable<OutboxMessage> Owned(int id, Guid owner, string destination)
        => db.Set<OutboxMessage>().Where(x => x.Id == id && x.Destination == destination &&
            x.RedactedOnUtc == null && x.Status == OutboxStatus.Processing && x.LockId == owner &&
            x.LockedUntilUtc > DateTime.UtcNow);
}
