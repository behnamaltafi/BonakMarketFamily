using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Domain;
using BonakMarket.Data.Hooks;

namespace BonakMarket.Messaging.Domain;

[Table("MessagingOutboxMessage")]
[Hookable(false)]
[Index(nameof(MessageId), IsUnique = true, Name = "UX_MessagingOutbox_Message")]
[Index(nameof(Status), nameof(AvailableOnUtc), nameof(Id), Name = "IX_MessagingOutbox_Available")]
[Index(nameof(Status), nameof(NextRetryOnUtc), nameof(Id), Name = "IX_MessagingOutbox_Retry")]
[Index(nameof(Status), nameof(LockedUntilUtc), nameof(Id), Name = "IX_MessagingOutbox_Lease")]
[Index(nameof(Status), nameof(PublishedOnUtc), nameof(Id), Name = "IX_MessagingOutbox_Retention")]
[Index(nameof(PartitionKey), nameof(StoreId), nameof(Destination), nameof(Id), Name = "IX_MessagingOutbox_Partition")]
[Index(nameof(Status), nameof(RedactedOnUtc), nameof(PublishedOnUtc), nameof(Id), Name = "IX_MessagingOutbox_Redaction")]
[Index(nameof(Status), nameof(RedactedOnUtc), nameof(CancelledOnUtc), nameof(Id), Name = "IX_MessagingOutbox_Cancelled")]
[Index(nameof(CorrelationId), Name = "IX_MessagingOutbox_Correlation")]
public sealed class OutboxMessage : BaseEntity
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
    public string Destination { get; set; }
    public OutboxStatus Status { get; set; }
    public DateTime CreatedOnUtc { get; set; }
    public DateTime? PublishedOnUtc { get; set; }
}
