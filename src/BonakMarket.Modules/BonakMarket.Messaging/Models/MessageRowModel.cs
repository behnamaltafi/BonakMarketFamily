using BonakMarket.Web.Modelling;

namespace BonakMarket.Messaging.Models;

[LocalizedDisplay("Plugins.Messaging.Fields.")]
public sealed class MessageRowModel : EntityModelBase
{
    [LocalizedDisplay("*MessageId")]
    public Guid MessageId { get; set; }

    [LocalizedDisplay("*MessageType")]
    public string MessageType { get; set; }

    [LocalizedDisplay("*MessageVersion")]
    public int MessageVersion { get; set; }

    [LocalizedDisplay("*Route")]
    public string Route { get; set; }

    [LocalizedDisplay("*Status")]
    public int Status { get; set; }

    [LocalizedDisplay("*Status")]
    public string StatusLabel { get; set; }

    [LocalizedDisplay("*Priority")]
    public int Priority { get; set; }

    [LocalizedDisplay("*AttemptCount")]
    public int AttemptCount { get; set; }

    [LocalizedDisplay("*MaxAttempts")]
    public int MaxAttempts { get; set; }

    [LocalizedDisplay("*CreatedOnUtc")]
    public DateTime CreatedOnUtc { get; set; }

    [LocalizedDisplay("*CompletedOnUtc")]
    public DateTime? CompletedOnUtc { get; set; }

    [LocalizedDisplay("*NextRetryOnUtc")]
    public DateTime? NextRetryOnUtc { get; set; }

    [LocalizedDisplay("*CorrelationId")]
    public Guid? CorrelationId { get; set; }

    [LocalizedDisplay("*LastError")]
    public string LastError { get; set; }

    [LocalizedDisplay("*StoreId")]
    public int? StoreId { get; set; }

    [LocalizedDisplay("*DetailsUrl")]
    public string DetailsUrl { get; set; }

    [LocalizedDisplay("*RedactedOnUtc")]
    public DateTime? RedactedOnUtc { get; set; }
}
