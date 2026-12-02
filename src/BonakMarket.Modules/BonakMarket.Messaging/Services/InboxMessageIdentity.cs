using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

internal static class InboxMessageIdentity
{
    // Compare the immutable wire contract, not delivery/processing state.
    // A null requested schedule means "available immediately on first receipt".
    internal static bool Matches(InboxMessage stored, MessageEnvelope incoming)
    {
        return stored.MessageId == incoming.MessageId &&
            stored.MessageType == incoming.MessageType &&
            stored.MessageVersion == incoming.MessageVersion &&
            (stored.RedactedOnUtc.HasValue
                ? stored.ContentFingerprint == MessageContentFingerprint.Compute(incoming.Payload, incoming.Headers)
                : stored.Payload == incoming.Payload && stored.Headers == incoming.Headers) &&
            stored.Source == incoming.Source &&
            stored.CorrelationId == incoming.CorrelationId &&
            stored.CausationId == incoming.CausationId &&
            stored.PartitionKey == incoming.PartitionKey &&
            stored.StoreId == incoming.StoreId &&
            stored.Priority == incoming.Priority &&
            stored.MaxAttempts == incoming.MaxAttempts &&
            (!incoming.AvailableOnUtc.HasValue || stored.AvailableOnUtc == incoming.AvailableOnUtc.Value);
    }
}
