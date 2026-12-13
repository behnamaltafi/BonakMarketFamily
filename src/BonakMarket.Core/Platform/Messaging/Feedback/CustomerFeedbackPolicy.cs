namespace BonakMarket.Core.Messaging;

/// <summary>Validates input and defines conversation state transitions independently of delivery channels.</summary>
public static class CustomerFeedbackPolicy
{
    public static string Normalize(string value, int limit)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > limit)
        {
            throw new CustomerFeedbackException(CustomerFeedbackError.InvalidInput);
        }
        return normalized;
    }

    public static CustomerFeedbackStatus AfterReply(CustomerFeedbackStatus status, bool isStaff)
    {
        if (status == CustomerFeedbackStatus.Closed)
        {
            throw new CustomerFeedbackException(CustomerFeedbackError.Closed);
        }
        return isStaff ? CustomerFeedbackStatus.PendingCustomer : CustomerFeedbackStatus.PendingAdmin;
    }

    public static CustomerFeedbackStatus AfterReopen(bool isStaff) =>
        isStaff ? CustomerFeedbackStatus.PendingCustomer : CustomerFeedbackStatus.PendingAdmin;
}
