using BonakMarket.Core.Data;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

internal sealed class OutboxPublisher(SmartDbContext db) : IOutboxPublisher
{
    public void Enqueue(MessageEnvelope message, string destination)
        => Stage(db, message, destination);

    internal static void Stage(SmartDbContext db, MessageEnvelope message, string destination)
    {
        MessageValidation.Validate(message, destination);
        var now = DateTime.UtcNow;
        db.Set<OutboxMessage>().Add(new OutboxMessage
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
            Destination = destination,
            CreatedOnUtc = now,
            Status = OutboxStatus.Pending
        });
    }
}
