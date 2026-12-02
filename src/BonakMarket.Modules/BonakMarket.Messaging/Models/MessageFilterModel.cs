using BonakMarket.Web.Modelling;

namespace BonakMarket.Messaging.Models;

[LocalizedDisplay("Plugins.Messaging.Fields.")]
public sealed class MessageFilterModel : ModelBase
{
    [LocalizedDisplay("*Search")]
    public string Search { get; set; }

    [LocalizedDisplay("*Status")]
    public int? Status { get; set; }

    [LocalizedDisplay("*CorrelationId")]
    public Guid? CorrelationId { get; set; }

    [LocalizedDisplay("*StoreId")]
    public int? StoreId { get; set; }

    [LocalizedDisplay("*FromUtc")]
    public DateTime? FromUtc { get; set; }

    [LocalizedDisplay("*ToUtc")]
    public DateTime? ToUtc { get; set; }
}
