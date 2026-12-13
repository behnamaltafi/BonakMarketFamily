namespace BonakMarket.Core.Messaging;

/// <summary>A rejected feedback operation, safe to map to a transport error.</summary>
public sealed class CustomerFeedbackException(CustomerFeedbackError error) : Exception(error.ToString())
{
    public CustomerFeedbackError Error { get; } = error;
}
