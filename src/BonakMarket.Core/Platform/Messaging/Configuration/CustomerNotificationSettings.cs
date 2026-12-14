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
}
