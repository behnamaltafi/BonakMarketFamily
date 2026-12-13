namespace BonakMarket.Admin.Models.Customers;

/// <summary>One conversation page with server-computed write capability.</summary>
public sealed record FeedbackAdminDetailModel(FeedbackAdminRow Feedback, IReadOnlyList<FeedbackAdminMessage> Messages,
    int Page, int TotalPages, bool CanUpdate);
