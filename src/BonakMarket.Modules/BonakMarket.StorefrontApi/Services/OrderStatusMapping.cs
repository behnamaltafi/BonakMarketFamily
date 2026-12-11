using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Checkout.Shipping;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.Core.Localization;

namespace BonakMarket.StorefrontApi.Services;

public static class OrderStatusMapping
{
    public static OrderStatusDto Order(int id) => OrderCore(id);

    public static OrderStatusDto Order(int id, ILocalizationService localization) =>
        Localize(OrderCore(id), (OrderStatus)id, localization);

    public static OrderStatusDto Payment(int id) => PaymentCore(id);

    public static OrderStatusDto Payment(int id, ILocalizationService localization) =>
        Localize(PaymentCore(id), (PaymentStatus)id, localization);

    public static OrderStatusDto Shipping(int id) => ShippingCore(id);

    public static OrderStatusDto Shipping(int id, ILocalizationService localization) =>
        Localize(ShippingCore(id), (ShippingStatus)id, localization);

    public static OrderStatusDto Return(int id) => ReturnCore(id);

    public static OrderStatusDto Return(int id, ILocalizationService localization) =>
        Localize(ReturnCore(id), (ReturnCaseStatus)id, localization);

    private static OrderStatusDto Localize<T>(OrderStatusDto value, T status, ILocalizationService localization) where T : struct
    {
        if (localization == null || value.Code == "unknown") return value;
        var title = localization.GetLocalizedEnum(status);
        return string.IsNullOrWhiteSpace(title) ? value : value with { Title = title };
    }

    private static OrderStatusDto OrderCore(int id) => (OrderStatus)id switch
    {
        OrderStatus.Pending => new(id, "pending", "Pending"),
        OrderStatus.Processing => new(id, "processing", "Processing"),
        OrderStatus.Complete => new(id, "complete", "Complete"),
        OrderStatus.Cancelled => new(id, "cancelled", "Cancelled"),
        _ => new(id, "unknown", "Unknown")
    };

    private static OrderStatusDto PaymentCore(int id) => (PaymentStatus)id switch
    {
        PaymentStatus.Pending => new(id, "pending", "Pending"),
        PaymentStatus.Authorized => new(id, "authorized", "Authorized"),
        PaymentStatus.Paid => new(id, "paid", "Paid"),
        PaymentStatus.PartiallyRefunded => new(id, "partially_refunded", "Partially refunded"),
        PaymentStatus.Refunded => new(id, "refunded", "Refunded"),
        PaymentStatus.Voided => new(id, "voided", "Voided"),
        _ => new(id, "unknown", "Unknown")
    };

    private static OrderStatusDto ShippingCore(int id) => (ShippingStatus)id switch
    {
        ShippingStatus.ShippingNotRequired => new(id, "not_required", "Shipping not required"),
        ShippingStatus.NotYetShipped => new(id, "not_yet_shipped", "Not yet shipped"),
        ShippingStatus.PartiallyShipped => new(id, "partially_shipped", "Partially shipped"),
        ShippingStatus.Shipped => new(id, "shipped", "Shipped"),
        ShippingStatus.Delivered => new(id, "delivered", "Delivered"),
        _ => new(id, "unknown", "Unknown")
    };
    private static OrderStatusDto ReturnCore(int id) => (ReturnCaseStatus)id switch
    {
        ReturnCaseStatus.Pending => new(id, "pending", "Pending"),
        ReturnCaseStatus.Received => new(id, "received", "Received"),
        ReturnCaseStatus.ReturnAuthorized => new(id, "authorized", "Return authorized"),
        ReturnCaseStatus.ItemsRepaired => new(id, "repaired", "Items repaired"),
        ReturnCaseStatus.ItemsRefunded => new(id, "refunded", "Items refunded"),
        ReturnCaseStatus.RequestRejected => new(id, "rejected", "Request rejected"),
        ReturnCaseStatus.Cancelled => new(id, "cancelled", "Cancelled"),
        _ => new(id, "unknown", "Unknown")
    };
}
