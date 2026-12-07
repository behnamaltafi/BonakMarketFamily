using BonakMarket.Collections;
using BonakMarket.Core.Checkout.Shipping.Scheduling;

namespace BonakMarket.Admin.Models.Shipping;

[LocalizedDisplay("Admin.Configuration.Shipping.Scheduling.")]
public class DeliveryReservationsAdminModel : ModelBase
{
    public int StoreId { get; set; }
    public int ShippingMethodId { get; set; }
    [LocalizedDisplay("Admin.Orders.List.DeliverySlotId")]
    public int? SlotId { get; set; }
    [LocalizedDisplay("*ReservationStatus")]
    public DeliveryReservationStatus? Status { get; set; }
    [LocalizedDisplay("*OrderId")]
    public int? OrderId { get; set; }
    public string TimeZoneId { get; set; }
    public IPagedList<DeliveryReservationRowModel> Rows { get; set; }
}
