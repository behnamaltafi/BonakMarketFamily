using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

// Called only inside the receiver or local transport's serializable transaction.
internal sealed class InboxStager(SmartDbContext db)
{
    internal async Task<int> StageAsync(
        MessageEnvelope message, IReadOnlyCollection<string> consumers, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction == null || consumers.Count == 0)
        {
            throw new InvalidOperationException("Inbox staging requires a transaction and a subscription.");
        }

        foreach (var consumer in consumers)
        {
            MessageValidation.Validate(message, consumer);
            MessageValidation.ValidateConsumerName(consumer);
        }

        var existing = await db.Set<InboxMessage>().AsNoTracking()
            .Where(x => x.MessageId == message.MessageId).ToListAsync(cancellationToken);
        if (existing.Any(x => !InboxMessageIdentity.Matches(x, message)))
        {
            throw new MessageRoutingException("message_identity_conflict");
        }

        var received = existing.Select(x => x.ConsumerName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var count = 0;
        var now = DateTime.UtcNow;
        foreach (var consumer in consumers)
        {
            if (!received.Add(consumer))
            {
                continue;
            }

            db.Set<InboxMessage>().Add(new InboxMessage
            {
                MessageId = message.MessageId,
                MessageType = message.MessageType,
                MessageVersion = message.MessageVersion,
                Payload = message.Payload,
                Headers = message.Headers,
                Source = message.Source,
                CorrelationId = message.CorrelationId,
                CausationId = message.CausationId,
                PartitionKey = message.PartitionKey,
                StoreId = message.StoreId,
                Priority = message.Priority,
                MaxAttempts = message.MaxAttempts,
                AvailableOnUtc = message.AvailableOnUtc ?? now,
                ConsumerName = consumer,
                ReceivedOnUtc = now,
                Status = InboxStatus.Received
            });
            count++;
        }

        return count;
    }
}
