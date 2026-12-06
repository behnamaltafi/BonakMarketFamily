using BonakMarket.Web.Modelling;

namespace BonakMarket.Messaging.Models;

[LocalizedDisplay("Plugins.Messaging.Fields.")]
public sealed class MessageDetailsModel : ModelBase
{
    [LocalizedDisplay("*IsInbox")]
    public bool IsInbox { get; set; }

    [LocalizedDisplay("*Message")]
    public MessageRowModel Message { get; set; }

    [LocalizedDisplay("*History")]
    public IReadOnlyList<MessageHistoryRowModel> History { get; set; }

    [LocalizedDisplay("*HistoryPage")]
    public int HistoryPage { get; set; }

    [LocalizedDisplay("*HasMoreHistory")]
    public bool HasMoreHistory { get; set; }
}
