#nullable enable

namespace BonakMarket.Messaging.Contracts;

/// <summary>
/// Stages a message in the current scoped SmartDbContext.
/// Does not save, commit, send or create a separate transaction.
/// The caller must commit it together with its business operation.
/// </summary>
public interface IOutboxPublisher
{
    void Enqueue(MessageEnvelope message, string destination);
}
