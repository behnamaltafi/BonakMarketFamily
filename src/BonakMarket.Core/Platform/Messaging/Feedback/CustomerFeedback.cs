using BonakMarket.Data.Hooks;

namespace BonakMarket.Core.Messaging;

/// <summary>A private support conversation in one store.</summary>
[Hookable(false)]
public sealed class CustomerFeedback : BaseEntity
{
    public const int SubjectLimit = 200;
    public const int MessageLimit = 4000;

    public int CustomerId { get; set; }
    public int StoreId { get; set; }
    // Historical reference, validated against native order ownership at creation.
    public int? OrderId { get; set; }
    public Guid RequestKey { get; set; }
    public string Subject { get; set; }
    public CustomerFeedbackType Type { get; set; }
    public CustomerFeedbackStatus Status { get; set; }
    public int Revision { get; set; }
    public DateTime CreatedOnUtc { get; set; }
    public DateTime UpdatedOnUtc { get; set; }
    public DateTime? ClosedOnUtc { get; set; }
    public ICollection<CustomerFeedbackMessage> Messages { get; set; } = new List<CustomerFeedbackMessage>();
}
