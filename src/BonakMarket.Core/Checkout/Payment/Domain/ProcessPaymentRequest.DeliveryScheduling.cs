namespace BonakMarket.Core.Checkout.Payment;

public partial class ProcessPaymentRequest
{
    /// <summary>Optional owned provisional delivery reservation, resolved by the checkout adapter.</summary>
    public int? DeliveryReservationId { get; set; }

    /// <summary>Expected reservation version; stale checkout selections cannot be committed.</summary>
    public int? DeliveryReservationVersion { get; set; }
}
