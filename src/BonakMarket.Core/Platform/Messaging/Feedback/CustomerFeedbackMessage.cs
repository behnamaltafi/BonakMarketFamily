using BonakMarket.Data.Hooks;

namespace BonakMarket.Core.Messaging;

/// <summary>An immutable plain-text message. Staff identity is not part of the customer contract.</summary>
[Hookable(false)]
public sealed class CustomerFeedbackMessage : BaseEntity
{
    public int FeedbackId { get; set; }
    public int? SenderId { get; set; }
    public bool IsStaff { get; set; }
    public string Message { get; set; }
    public DateTime CreatedOnUtc { get; set; }
}
