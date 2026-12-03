using System.Data;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

internal sealed class LocalMessageTransport(
    SmartDbContext db, MessageHandlerRegistry registry, InboxStager stager) : IMessageTransport
{
    public string Destination => MessageDestinations.Local;

    public async Task<bool> DispatchAsync(int id, Guid lockId, CancellationToken cancellationToken)
    {
        if (id <= 0 || lockId == Guid.Empty)
        {
            throw new ArgumentException("A valid outbox claim is required.");
        }

        DeliveryScope.EnsureClean(db);
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        try
        {
            var claim = db.Set<OutboxMessage>().Where(x =>
                x.Id == id && x.RedactedOnUtc == null && x.Status == OutboxStatus.Processing && x.LockId == lockId &&
                x.LockedUntilUtc > DateTime.UtcNow && x.Destination == Destination);

            var row = await claim.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
            if (row == null)
            {
                return false;
            }

            var envelope = MessageEnvelopeMapper.From(row);
            var consumers = registry.ResolveConsumers(envelope);

            // The guarded update and all inbox inserts share one transaction.
            // Neither becomes visible if a subscription, insert or commit fails.
            var updated = await claim.ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.Status, OutboxStatus.Published)
                .SetProperty(x => x.PublishedOnUtc, (DateTime?)DateTime.UtcNow)
                .SetProperty(x => x.LockId, (Guid?)null)
                .SetProperty(x => x.LockedUntilUtc, (DateTime?)null)
                .SetProperty(x => x.NextRetryOnUtc, (DateTime?)null)
                .SetProperty(x => x.LastError, (string)null), cancellationToken);
            if (updated != 1)
            {
                return false;
            }

            var count = await stager.StageAsync(envelope, consumers, cancellationToken);
            await DeliveryScope.SaveStagedAsync(db, count, cancellationToken);
            await MessageHistoryStore.FinishAsync(db, false, id, lockId, "published", null, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }
}
