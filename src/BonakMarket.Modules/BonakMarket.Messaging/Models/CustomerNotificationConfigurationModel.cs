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

    [LocalizedDisplay("*SmsEnabled")]
    public bool SmsEnabled { get; set; }

    [LocalizedDisplay("*OrderPlacedSms")]
    public bool OrderPlacedSms { get; set; }

    [LocalizedDisplay("*PaymentConfirmedSms")]
    public bool PaymentConfirmedSms { get; set; }

    [LocalizedDisplay("*OrderShippedSms")]
    public bool OrderShippedSms { get; set; }

    [LocalizedDisplay("*OrderDeliveredSms")]
    public bool OrderDeliveredSms { get; set; }

    [LocalizedDisplay("*OrderCancelledSms")]
    public bool OrderCancelledSms { get; set; }

    [LocalizedDisplay("*StockInApp")]
    public bool StockInApp { get; set; }

    [LocalizedDisplay("*StockSms")]
    public bool StockSms { get; set; }
    [LocalizedDisplay("*ListStockInApp")]
    public bool ListStockInApp { get; set; }

    [LocalizedDisplay("*ListPriceDropInApp")]
    public bool ListPriceDropInApp { get; set; }

    [LocalizedDisplay("*ListDiscountInApp")]
    public bool ListDiscountInApp { get; set; }
}

