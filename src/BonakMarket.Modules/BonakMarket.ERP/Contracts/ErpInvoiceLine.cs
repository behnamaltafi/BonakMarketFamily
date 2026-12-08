#nullable enable
using System.Text.Json.Serialization;

namespace BonakMarket.ERP.Contracts;

/// <summary>Read-only ERP invoicedetails projection. Monetary values remain in the source unit.</summary>
public sealed record ErpInvoiceLine(
    [property: JsonPropertyName("Id")] int Id,
    [property: JsonPropertyName("SaleId")] int InvoiceId,
    [property: JsonPropertyName("SaleNo")] int InvoiceNumber,
    [property: JsonPropertyName("GoodsRef")] int ProductId,
    [property: JsonPropertyName("TotalQty")] decimal? Quantity,
    [property: JsonPropertyName("UnitPrice")] decimal? UnitPrice,
    [property: JsonPropertyName("NetAmount")] decimal? NetAmount)
{
    [JsonPropertyName("CustRef")] public int? CustomerId { get; init; }
    [JsonPropertyName("IsDeleted")] public bool? IsDeleted { get; init; }
    [JsonPropertyName("IsPrize")] public int? IsPrize { get; init; }
}
