#nullable enable
using System.Text.Json.Serialization;

namespace BonakMarket.ERP.Contracts;

/// <summary>Read-only ERP returnedinvoices projection. Monetary values remain in the source unit.</summary>
public sealed record ErpReturnLine(
    [property: JsonPropertyName("Id")] int Id,
    [property: JsonPropertyName("RetSaleId")] int ReturnId,
    [property: JsonPropertyName("RetSaleNo")] int ReturnNumber,
    [property: JsonPropertyName("SaleNo")] int? InvoiceNumber,
    [property: JsonPropertyName("GoodsRef")] int ProductId,
    [property: JsonPropertyName("TotalQty")] decimal? Quantity,
    [property: JsonPropertyName("NetAmount")] decimal? NetAmount);
