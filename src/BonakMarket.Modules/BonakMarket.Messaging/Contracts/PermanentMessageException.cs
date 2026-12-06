#nullable enable

namespace BonakMarket.Messaging.Contracts;

/// <summary>Signals a non-retryable business failure. Do not put sensitive data in the exception.</summary>
public sealed class PermanentMessageException : Exception
{
    public PermanentMessageException() : base("Permanent message failure.")
    {
    }
}
