#nullable enable

namespace BonakMarket.Messaging.Contracts;

/// <summary>
/// Persists a message for an explicitly registered consumer in a dedicated scope.
/// Returns true for a new receipt and false for an identical existing receipt.
/// A transport may acknowledge only after this method returns successfully.
/// This is an internal application integration contract, not a public HTTP endpoint.
/// </summary>
public interface IInboxReceiver
{
    /// <summary>Persists the message for the specified consumer and reports whether it is new.</summary>
    Task<bool> ReceiveAsync(MessageEnvelope message, string consumerName, CancellationToken cancellationToken = default);
}
