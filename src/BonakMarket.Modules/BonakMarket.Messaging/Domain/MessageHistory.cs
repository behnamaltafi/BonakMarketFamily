using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Data.Hooks;
using BonakMarket.Domain;

namespace BonakMarket.Messaging.Domain;

[Table("MessagingHistory")]
[Hookable(false)]
[Index(nameof(IsInbox), nameof(MessageRowId), nameof(Id), Name = "IX_MessagingHistory_Row")]
[Index(nameof(Action), nameof(FinishedOnUtc), nameof(Id), Name = "IX_MessagingHistory_Retention")]
[Index(nameof(LockId), IsUnique = true, Name = "UX_MessagingHistory_Lock")]
public sealed class MessageHistory : BaseEntity
{
    public bool IsInbox { get; set; }
    public int MessageRowId { get; set; }
    public int AttemptNumber { get; set; }
    public Guid? LockId { get; set; }
    [Required, MaxLength(32)]
    public string Action { get; set; }
    [Required, MaxLength(32)]
    public string Outcome { get; set; }
    [MaxLength(120)]
    public string ErrorCode { get; set; }
    public int? ActorCustomerId { get; set; }
    [MaxLength(500)]
    public string Reason { get; set; }
    public DateTime StartedOnUtc { get; set; }
    public DateTime? FinishedOnUtc { get; set; }
}
