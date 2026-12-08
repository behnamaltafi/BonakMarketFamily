#nullable enable
using System.Text.Json.Serialization;

namespace BonakMarket.ERP.Contracts;

/// <summary>Read-only ERP orders projection. Monetary values remain in the source unit.</summary>
public sealed record ErpOrderItem(
    [property: JsonPropertyName("OrderItemId")] int ItemId,
    [property: JsonPropertyName("OrderId")] int OrderId,
    [property: JsonPropertyName("OrderNo")] int OrderNumber,
    [property: JsonPropertyName("OrderDate")] string? OrderDate,
    [property: JsonPropertyName("CustRef")] int CustomerId,
    [property: JsonPropertyName("GoodsRef")] int ProductId,
    [property: JsonPropertyName("OrderTotalQty")] decimal? Quantity,
    [property: JsonPropertyName("SalePrice")] decimal? UnitPrice,
    [property: JsonPropertyName("PayableAmount")] decimal? PayableAmount,
    [property: JsonPropertyName("OrderStatus")] string? Status);
