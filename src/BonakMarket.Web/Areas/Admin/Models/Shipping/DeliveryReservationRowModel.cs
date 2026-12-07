using BonakMarket.Core.Checkout.Shipping.Scheduling;

namespace BonakMarket.Admin.Models.Shipping;

public class DeliveryReservationRowModel
{
    public int Id { get; set; }
    public int SlotId { get; set; }
    public int? OrderId { get; set; }
    public int CustomerId { get; set; }
    public DeliveryReservationStatus Status { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public DateTime CreatedOnUtc { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public bool OrderIsVisible { get; set; }
}
