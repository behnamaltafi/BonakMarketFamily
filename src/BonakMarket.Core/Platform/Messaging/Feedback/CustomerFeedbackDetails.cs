using BonakMarket.Collections;

namespace BonakMarket.Core.Messaging;

/// <summary>Conversation header and one page of messages.</summary>
public sealed record CustomerFeedbackDetails(CustomerFeedback Feedback, IPagedList<CustomerFeedbackMessage> Messages);
