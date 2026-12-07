using BonakMarket.Core.Checkout.Shipping.Scheduling;

namespace BonakMarket.Admin.Models.Shipping;

[LocalizedDisplay("Admin.Configuration.Shipping.Scheduling.")]
public class DeliveryReservationRowModel
{
    [LocalizedDisplay("Admin.Common.ID")]
    public int Id { get; set; }
    [LocalizedDisplay("Admin.Orders.List.DeliverySlotId")]
    public int SlotId { get; set; }
    [LocalizedDisplay("*OrderId")]
    public int? OrderId { get; set; }
    [LocalizedDisplay("Admin.Orders.Fields.Customer")]
    public int CustomerId { get; set; }
    [LocalizedDisplay("*ReservationStatus")]
    public DeliveryReservationStatus Status { get; set; }
    [LocalizedDisplay("*Fields.StartTime")]
    public DateTime StartUtc { get; set; }
    [LocalizedDisplay("*Fields.EndTime")]
    public DateTime EndUtc { get; set; }
    [LocalizedDisplay("Common.CreatedOn")]
    public DateTime CreatedOnUtc { get; set; }
    [LocalizedDisplay("*ExpiresAt")]
    public DateTime? ExpiresAtUtc { get; set; }
    public bool OrderIsVisible { get; set; }
}
