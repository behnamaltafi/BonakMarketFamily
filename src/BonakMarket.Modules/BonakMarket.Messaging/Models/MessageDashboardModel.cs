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
}
