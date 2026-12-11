#nullable enable
using System.Text.Json.Serialization;

namespace BonakMarket.ERP.Contracts;

/// <summary>Read-only ERP invoices projection. Monetary values remain in the source unit.</summary>
public sealed record ErpInvoice(
    [property: JsonPropertyName("Id")] int Id,
    [property: JsonPropertyName("SaleNo")] int Number,
    [property: JsonPropertyName("SaleDate")] string? Date,
    [property: JsonPropertyName("CustRef")] int CustomerId,
    [property: JsonPropertyName("OrderRef")] int? OrderId,
    [property: JsonPropertyName("SaleTotalAmount")] decimal? PayableAmount,
    [property: JsonPropertyName("payAmount")] decimal? SettledAmount);
