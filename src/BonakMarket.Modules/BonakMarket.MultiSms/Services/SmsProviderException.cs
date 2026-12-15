using System.Threading;
using BonakMarket.MultiSms.Configuration;

namespace BonakMarket.MultiSms.Services;

/// <summary>
/// Only explicit provider rejection is safe for automatic failover.
/// Timeouts, connection resets and malformed responses are ambiguous: the SMS may already exist.
/// </summary>
public sealed class SmsProviderException : Exception
{
    public SmsProviderException(string message, bool safeToFailover = false,
        int? httpStatusCode = null, int? providerStatus = null, int? providerErrorCode = null,
        SmsFailureReason reason = SmsFailureReason.None)
        : base(message)
    {
        SafeToFailover = safeToFailover;
        HttpStatusCode = httpStatusCode;
        ProviderStatus = providerStatus;
        ProviderErrorCode = providerErrorCode;
        Reason = reason;
    }

    public bool SafeToFailover { get; }
    public int? HttpStatusCode { get; }
    public int? ProviderStatus { get; }
    public int? ProviderErrorCode { get; }
    public SmsFailureReason Reason { get; }
}
