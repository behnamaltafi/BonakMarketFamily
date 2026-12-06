namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Lifecycle of a delivery capacity allocation.</summary>
public enum DeliveryReservationStatus
{
    /// <summary>Provisional allocation with an expiry.</summary>
    Held = 1,

    /// <summary>Allocation committed to an order.</summary>
    Confirmed = 2,

    /// <summary>Allocation explicitly released.</summary>
    Released = 3,

    /// <summary>Provisional allocation expired.</summary>
    Expired = 4,

    /// <summary>Allocation protected while a payment attempt has an unresolved outcome.</summary>
    PaymentPending = 5
}
