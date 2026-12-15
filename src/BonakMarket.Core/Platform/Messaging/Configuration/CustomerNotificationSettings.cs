using BonakMarket.Core.Configuration;

namespace BonakMarket.Core.Messaging;

/// <summary>Controls generation of customer notifications, independently of business events.</summary>
public sealed class CustomerNotificationSettings : ISettings
{
    /// <summary>Enables notification generation within the configured scope.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Enables the in-app order placement milestone.</summary>
    public bool OrderPlaced { get; set; } = true;

    /// <summary>Enables the in-app payment confirmation milestone.</summary>
    public bool PaymentConfirmed { get; set; } = true;

    /// <summary>Enables the in-app whole-order shipping milestone.</summary>
    public bool OrderShipped { get; set; } = true;

    /// <summary>Enables the in-app whole-order delivery milestone.</summary>
    public bool OrderDelivered { get; set; } = true;

    /// <summary>Enables the in-app order cancellation milestone.</summary>
    public bool OrderCancelled { get; set; } = true;

    /// <summary>Enables transactional SMS independently of the in-app preference.</summary>
    public bool SmsEnabled { get; set; }

    /// <summary>Enables placement SMS, including paid placement when applicable.</summary>
    public bool OrderPlacedSms { get; set; }

    /// <summary>Enables separate payment confirmation SMS.</summary>
    public bool PaymentConfirmedSms { get; set; }

    /// <summary>Enables whole-order shipping SMS.</summary>
    public bool OrderShippedSms { get; set; }

    /// <summary>Enables whole-order delivery SMS.</summary>
    public bool OrderDeliveredSms { get; set; }

    /// <summary>Enables order cancellation SMS, not refund confirmation.</summary>
    public bool OrderCancelledSms { get; set; }

    /// <summary>Allows explicit back-in-stock in-app requests.</summary>
    public bool StockInApp { get; set; }

    /// <summary>Allows explicit back-in-stock SMS requests independently of transactional SMS.</summary>
    public bool StockSms { get; set; }
    /// <summary>Allows saved-list availability in-app notifications.</summary>
    public bool ListStockInApp { get; set; }

    /// <summary>Allows saved-list price decrease in-app notifications.</summary>
    public bool ListPriceDropInApp { get; set; }

    /// <summary>Allows saved-list discount in-app notifications.</summary>
    public bool ListDiscountInApp { get; set; }
    /// <summary>Server-generated global epoch for saved-list policy edits.</summary>
    [GlobalSetting]
    public string ListPolicyRevision { get; set; } = string.Empty;
}


