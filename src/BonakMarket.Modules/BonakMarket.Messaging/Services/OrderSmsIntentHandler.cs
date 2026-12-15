using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

// Local inbox transaction: deduplicate and stage the external message only.
// Unique-key races are retried by the existing worker, never by order checkout.
internal sealed class OrderSmsIntentHandler(SmartDbContext db, IOutboxPublisher publisher)
    : IMessageHandler<OrderSmsIntent>
{
    /// <inheritdoc/>
    public async Task HandleAsync(OrderSmsIntent message, MessageEnvelope envelope, CancellationToken cancellationToken)
    {
        if (!message.IsValid || envelope.StoreId != message.StoreId ||
            envelope.CorrelationId != message.OrderGuid)
        {
            throw new PermanentMessageException();
        }

        Guid id = message.DeliveryId();
        var existing = await db.Set<OutboxMessage>().AsNoTracking().Where(x => x.MessageId == id)
            .Select(x => new { x.MessageType, x.Destination, x.StoreId, x.CorrelationId })
            .SingleOrDefaultAsync(cancellationToken);
        if (existing != null)
        {
            // A retained terminal row is also a tombstone, including suppression.
            if (existing.MessageType != OrderSmsIntent.DeliveryType ||
                existing.Destination != MessageDestinations.OrderSms ||
                existing.StoreId != message.StoreId || existing.CorrelationId != message.OrderGuid)
            {
                throw new MessageRoutingException("message_identity_conflict");
            }

            return;
        }

        publisher.Enqueue(message.Envelope(true, id), MessageDestinations.OrderSms);
    }
}
