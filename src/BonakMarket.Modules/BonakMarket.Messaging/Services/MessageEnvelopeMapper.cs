using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

internal static class MessageEnvelopeMapper
{
    internal static MessageEnvelope From(OutboxMessage message) => new()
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
        AvailableOnUtc = DateTime.SpecifyKind(message.AvailableOnUtc, DateTimeKind.Utc)
    };

    internal static MessageEnvelope From(InboxMessage message) => new()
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
        AvailableOnUtc = DateTime.SpecifyKind(message.AvailableOnUtc, DateTimeKind.Utc)
    };
}
