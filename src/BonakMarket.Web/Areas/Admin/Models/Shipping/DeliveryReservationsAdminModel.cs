using BonakMarket.Collections;
using BonakMarket.Core.Checkout.Shipping.Scheduling;

namespace BonakMarket.Admin.Models.Shipping;

public class DeliveryReservationsAdminModel : ModelBase
{
    public int StoreId { get; set; }
    public int ShippingMethodId { get; set; }
    public int? SlotId { get; set; }
    public DeliveryReservationStatus? Status { get; set; }
    public int? OrderId { get; set; }
    public string TimeZoneId { get; set; }
    public IPagedList<DeliveryReservationRowModel> Rows { get; set; }
}
