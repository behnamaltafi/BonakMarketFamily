#nullable enable

namespace BonakMarket.Messaging.Contracts;

/// <summary>
/// Handles a versioned durable message. Register a stable consumer name for each
/// subscription. Local handlers must use the processor's scoped context; external
/// effects require a separate idempotency/reconciliation policy.
/// Do not perform HTTP, SMS, email, other external writes, or use a separate context
/// or commit the processor transaction. Use explicit envelope StoreId and business
/// identity rather than a request-bound work context. Honor cancellation.
/// </summary>
public interface IMessageHandler<in TMessage>
{
    /// <summary>Handles the message within the processor's application scope.</summary>
    Task HandleAsync(TMessage message, MessageEnvelope envelope, CancellationToken cancellationToken);
}
