using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.StorefrontApi.Models;

public sealed class OrderDto
{
    public int Id { get; set; }
    public string OrderNumber { get; set; }
    public DateTime CreatedOnUtc { get; set; }
    /// <summary>Historical total in CustomerCurrencyCode; null if historical currency metadata is invalid.</summary>
    public decimal? OrderTotal { get; set; }
    public int OrderStatusId { get; set; }
    public int PaymentStatusId { get; set; }
    public int ShippingStatusId { get; set; }
    public string CustomerCurrencyCode { get; set; }
    public decimal CurrencyRate { get; set; }
    /// <summary>Historical amount denomination, not the current working currency.</summary>
    public string CurrencyCode => OrderTotal.HasValue ? CustomerCurrencyCode : null;
    public int ItemCount { get; set; }
    public int TotalQuantity { get; set; }
    public DateTime? PaidDateUtc { get; set; }
    private OrderStatusDto _orderStatus, _paymentStatus, _shippingStatus;
    public OrderStatusDto OrderStatus => _orderStatus ?? OrderStatusMapping.Order(OrderStatusId);
    public OrderStatusDto PaymentStatus => _paymentStatus ?? OrderStatusMapping.Payment(PaymentStatusId);
    public OrderStatusDto ShippingStatus => _shippingStatus ?? OrderStatusMapping.Shipping(ShippingStatusId);
    internal void LocalizeStatuses(BonakMarket.Core.Localization.ILocalizationService localization)
    {
        _orderStatus = OrderStatusMapping.Order(OrderStatusId, localization);
        _paymentStatus = OrderStatusMapping.Payment(PaymentStatusId, localization);
        _shippingStatus = OrderStatusMapping.Shipping(ShippingStatusId, localization);
    }
    public DateTime? ScheduledDeliveryStartUtc { get; set; }
    public DateTime? ScheduledDeliveryEndUtc { get; set; }
    public string ScheduledDeliveryTimeZoneId { get; set; }
    public IReadOnlyList<OrderProductPreviewDto> PreviewProducts { get; set; } = [];
}
