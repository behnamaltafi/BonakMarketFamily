#nullable enable

namespace BonakMarket.Messaging.Contracts;

/// <summary>
/// Handles a versioned durable message. Register a stable consumer name for each
/// subscription. Local handlers must use the processor's scoped context; external
/// effects require a separate idempotency/reconciliation policy.
/// </summary>
public interface IMessageHandler<in TMessage>
{
    Task HandleAsync(TMessage message, MessageEnvelope envelope, CancellationToken cancellationToken);
}
