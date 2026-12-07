#nullable enable

using BonakMarket.Core.Messaging;
using BonakMarket.MultiSms.Configuration;
using BonakMarket.MultiSms.Domain;

namespace BonakMarket.MultiSms.Services;

/// <summary>Storage abstraction so transport/failover can be unit-tested without SQL.</summary>
public interface ISmsHistoryWriter
{
    /// <summary>Starts a history record, or returns null when history is disabled or unavailable.</summary>
    Task<SmsMessage?> BeginAsync(
        SmsSendRequest request, SmsGatewaySettings settings, CancellationToken ct);

    /// <summary>Records an attempt for an existing history message without changing the transport outcome.</summary>
    Task RecordAttemptAsync(
        SmsMessage? message, string provider, string method, string status, string? messageId,
        string? errorCategory, DateTime startedOnUtc, int durationMs, CancellationToken ct);
}
