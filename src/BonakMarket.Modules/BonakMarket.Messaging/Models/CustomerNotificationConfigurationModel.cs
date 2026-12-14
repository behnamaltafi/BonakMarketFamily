using BonakMarket.Web.Modelling;

namespace BonakMarket.Messaging.Models;

[LocalizedDisplay("Plugins.Messaging.Notifications.Fields.")]
public sealed class CustomerNotificationConfigurationModel : ModelBase
{
    [LocalizedDisplay("*ExpectedStoreScope")]
    public int ExpectedStoreScope { get; set; }

    [LocalizedDisplay("*Enabled")]
    public bool Enabled { get; set; }

    [LocalizedDisplay("*OrderPlaced")]
    public bool OrderPlaced { get; set; }

    [LocalizedDisplay("*PaymentConfirmed")]
    public bool PaymentConfirmed { get; set; }

    [LocalizedDisplay("*OrderShipped")]
    public bool OrderShipped { get; set; }

    [LocalizedDisplay("*OrderDelivered")]
    public bool OrderDelivered { get; set; }

    [LocalizedDisplay("*OrderCancelled")]
    public bool OrderCancelled { get; set; }
}
