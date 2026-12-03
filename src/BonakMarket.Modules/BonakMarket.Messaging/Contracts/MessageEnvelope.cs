#nullable enable

namespace BonakMarket.Messaging.Contracts;

/// <summary>
/// A durable message with an explicit, stable wire identity and version.
/// Generate the message ID once per logical operation, including across producer retries.
/// </summary>
public sealed record MessageEnvelope
{
    public required Guid MessageId { get; init; }
    public required string MessageType { get; init; }
    public int MessageVersion { get; init; } = 1;
    public required string Payload { get; init; }
    public string? Headers { get; init; }
    public required string Source { get; init; }
    public Guid? CorrelationId { get; init; }
    public Guid? CausationId { get; init; }
    public string? PartitionKey { get; init; }
    public int? StoreId { get; init; }
    public int Priority { get; init; }
    public int MaxAttempts { get; init; } = 10;
    public DateTime? AvailableOnUtc { get; init; }
}
