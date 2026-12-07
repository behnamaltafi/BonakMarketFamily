using BonakMarket.Core.Checkout.Shipping.Scheduling;

namespace BonakMarket.Admin.Models.Shipping;

public class DeliveryCalendarAdminModel : ModelBase
{
    public int StoreId { get; set; }
    public int ShippingMethodId { get; set; }
    public DateTime Date { get; set; }
    public string TimeZoneId { get; set; }
    public bool CanReadOrders { get; set; }
    public List<DeliverySlot> Slots { get; set; } = new();
}
