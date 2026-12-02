using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Domain;
using BonakMarket.Data.Hooks;

namespace BonakMarket.Messaging.Domain;

[Table("MessagingInboxMessage")]
[Hookable(false)]
[Index(nameof(MessageId), nameof(ConsumerName), IsUnique = true, Name = "UX_MessagingInbox_Message")]
[Index(nameof(Status), nameof(AvailableOnUtc), nameof(Id), Name = "IX_MessagingInbox_Available")]
[Index(nameof(Status), nameof(NextRetryOnUtc), nameof(Id), Name = "IX_MessagingInbox_Retry")]
[Index(nameof(Status), nameof(LockedUntilUtc), nameof(Id), Name = "IX_MessagingInbox_Lease")]
[Index(nameof(Status), nameof(ProcessedOnUtc), nameof(Id), Name = "IX_MessagingInbox_Retention")]
[Index(nameof(PartitionKey), nameof(StoreId), nameof(ConsumerName), nameof(Id), Name = "IX_MessagingInbox_Partition")]
[Index(nameof(Status), nameof(RedactedOnUtc), nameof(ProcessedOnUtc), nameof(Id), Name = "IX_MessagingInbox_Redaction")]
[Index(nameof(Status), nameof(RedactedOnUtc), nameof(CancelledOnUtc), nameof(Id), Name = "IX_MessagingInbox_Cancelled")]
[Index(nameof(CorrelationId), Name = "IX_MessagingInbox_Correlation")]
public sealed class InboxMessage : BaseEntity
{
    public Guid MessageId { get; set; }
    [Required, MaxLength(200)]
    public string MessageType { get; set; }
    public int MessageVersion { get; set; }
    [Required]
    public string Payload { get; set; }
    public string Headers { get; set; }
    [Required, MaxLength(120)]
    public string Source { get; set; }
    public Guid? CorrelationId { get; set; }
    public Guid? CausationId { get; set; }
    [MaxLength(200)]
    public string PartitionKey { get; set; }
    public int? StoreId { get; set; }
    public int Priority { get; set; }
    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; }
    public int ManualAttemptsGranted { get; set; }
    public DateTime? CancelledOnUtc { get; set; }
    public DateTime? RedactedOnUtc { get; set; }
    [MaxLength(64)]
    public string ContentFingerprint { get; set; }
    public DateTime AvailableOnUtc { get; set; }
    public DateTime? NextRetryOnUtc { get; set; }
    public DateTime? LastAttemptOnUtc { get; set; }
    [MaxLength(2000)]
    public string LastError { get; set; }
    public Guid? LockId { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
    [Timestamp]
    public byte[] RowVersion { get; set; }
    [Required, MaxLength(120)]
    public string ConsumerName { get; set; }
    public InboxStatus Status { get; set; }
    public DateTime ReceivedOnUtc { get; set; }
    public DateTime? ProcessedOnUtc { get; set; }
}
