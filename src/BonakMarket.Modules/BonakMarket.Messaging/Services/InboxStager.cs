using BonakMarket.Core.Data;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

// Internal staging primitive only. The receiver/transport must own commit and
// duplicate handling before acknowledging a delivery.
internal sealed class InboxStager(SmartDbContext db)
{
    internal void Stage(MessageEnvelope message, string consumerName)
    {
        MessageValidation.Validate(message, consumerName);
        var now = DateTime.UtcNow;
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
            ConsumerName = consumerName,
            ReceivedOnUtc = now,
            Status = InboxStatus.Received
        });
    }
}
