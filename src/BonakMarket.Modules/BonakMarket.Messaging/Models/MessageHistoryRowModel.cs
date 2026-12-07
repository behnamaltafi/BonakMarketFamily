using BonakMarket.Web.Modelling;

namespace BonakMarket.Messaging.Models;

[LocalizedDisplay("Plugins.Messaging.Fields.")]
public sealed class MessageHistoryRowModel : ModelBase
{
    [LocalizedDisplay("*AttemptNumber")]
    public int AttemptNumber { get; set; }

    [LocalizedDisplay("*Action")]
    public string Action { get; set; }

    [LocalizedDisplay("*Outcome")]
    public string Outcome { get; set; }

    [LocalizedDisplay("*ErrorCode")]
    public string ErrorCode { get; set; }

    [LocalizedDisplay("*ActorCustomerId")]
    public int? ActorCustomerId { get; set; }

    [LocalizedDisplay("*Reason")]
    public string Reason { get; set; }

    [LocalizedDisplay("*StartedOnUtc")]
    public DateTime StartedOnUtc { get; set; }

    [LocalizedDisplay("*FinishedOnUtc")]
    public DateTime? FinishedOnUtc { get; set; }
}
