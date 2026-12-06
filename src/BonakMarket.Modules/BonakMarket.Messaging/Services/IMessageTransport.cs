#nullable enable

namespace BonakMarket.Messaging.Services;

internal interface IMessageTransport
{
    string Destination { get; }

    /// <summary>
    /// Delivers a claimed outbox row and finalizes it only if the lease is owned.
    /// Returns false for a missing, expired or superseded claim.
    /// </summary>
    Task<bool> DispatchAsync(int id, Guid lockId, CancellationToken cancellationToken);
}
