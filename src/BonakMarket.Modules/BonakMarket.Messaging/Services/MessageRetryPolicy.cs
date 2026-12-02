using System.Text.Json;
using BonakMarket.Messaging.Contracts;

namespace BonakMarket.Messaging.Services;

internal sealed class MessageRetryPolicy
{
    private static readonly int[] Delays = { 30, 60, 120, 300, 900, 1800, 3600, 7200, 14400, 28800 };

    internal RetryDecision Decide(Exception exception, QueueClaim claim, bool automaticRetry, DateTime nowUtc)
    {
        string code = exception switch
        {
            MessageRoutingException routing => routing.Code,
            JsonException => "invalid_message_payload",
            PermanentMessageException => "permanent_business_failure",
            OperationCanceledException => "processing_timeout",
            TimeoutException => "processing_timeout",
            _ => "processing_failed"
        };

        bool permanent = exception is MessageRoutingException or JsonException or PermanentMessageException;
        if (permanent || !automaticRetry || claim.AttemptCount >= claim.MaxAttempts)
        {
            return new RetryDecision(code, null);
        }

        int seconds = Delays[Math.Clamp(claim.AttemptCount - 1, 0, Delays.Length - 1)];
        double jitter = 0.8 + Random.Shared.NextDouble() * 0.4;
        return new RetryDecision(code, nowUtc.AddSeconds(seconds * jitter));
    }
}
