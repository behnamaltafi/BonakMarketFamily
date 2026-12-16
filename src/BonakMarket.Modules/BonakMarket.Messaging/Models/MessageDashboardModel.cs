using BonakMarket.Web.Modelling;

namespace BonakMarket.Messaging.Models;

[LocalizedDisplay("Plugins.Messaging.Fields.")]
public sealed class MessageDashboardModel : ModelBase
{
    [LocalizedDisplay("*OutboxWaiting")]
    public int OutboxWaiting { get; set; }

    [LocalizedDisplay("*InboxWaiting")]
    public int InboxWaiting { get; set; }

    [LocalizedDisplay("*Processing")]
    public int Processing { get; set; }

    [LocalizedDisplay("*DeadLetter")]
    public int DeadLetter { get; set; }

    [LocalizedDisplay("*RequiresReview")]
    public int RequiresReview { get; set; }

    [LocalizedDisplay("*CompletedLastDay")]
    public int CompletedLastDay { get; set; }

    [LocalizedDisplay("*OldestWaitingUtc")]
    public DateTime? OldestWaitingUtc { get; set; }

    [LocalizedDisplay("*ExpiredLeases")]
    public int ExpiredLeases { get; set; }

    [LocalizedDisplay("*DueMessages")]
    public int DueMessages { get; set; }

    [LocalizedDisplay("*RedactedMessages")]
    public int RedactedMessages { get; set; }

    [LocalizedDisplay("*WorkerState")]
    public string WorkerState { get; set; }

    [LocalizedDisplay("*LastWorkerActivityUtc")]
    public DateTime? LastWorkerActivityUtc { get; set; }

    [LocalizedDisplay("*LastSuccessfulTickUtc")]
    public DateTime? LastSuccessfulTickUtc { get; set; }
    /// <summary>Persistent scheduler status for the two notification passes and retention.</summary>
    public IReadOnlyList<NotificationTaskStatusModel> NotificationTasks { get; set; } = Array.Empty<NotificationTaskStatusModel>();
}

