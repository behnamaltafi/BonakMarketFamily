using System;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Contracts;

namespace BonakMarket.Core.Tests.Messaging;

public sealed class MessagingTransactionalTestHandler(SmartDbContext db, IOutboxPublisher outbox) : IMessageHandler<string>
{
    public async Task HandleAsync(string message, MessageEnvelope envelope, CancellationToken cancellationToken)
    {
        db.Set<MessagingTestRecord>().Add(new MessagingTestRecord { Name = message });
        outbox.Enqueue(new MessageEnvelope
        {
            MessageId = Guid.NewGuid(),
            MessageType = "test.child",
            Payload = "{}",
            Source = "tests",
            CausationId = envelope.MessageId
        }, MessageDestinations.Local);

        // A handler may use native services which save before the handler returns.
        // The processor must roll back even those saves if the handler fails.
        await db.SaveChangesAsync(cancellationToken);
        if (message == "fail")
        {
            throw new InvalidOperationException("Test failure after save.");
        }
    }
}
