namespace BonakMarket.Core.Messaging;

/// <summary>Expected feedback rejection reasons.</summary>
public enum CustomerFeedbackError
{
    AccessDenied,
    NotFound,
    InvalidInput,
    Conflict,
    Closed
}
