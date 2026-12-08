#nullable enable
using System.Text.Json.Serialization;

namespace BonakMarket.ERP.Contracts;

/// <summary>Read-only ERP settlements projection. Monetary values remain in the source unit.</summary>
public sealed record ErpSettlement(
    [property: JsonPropertyName("Id")] int Id,
    [property: JsonPropertyName("SaleId")] int InvoiceId,
    [property: JsonPropertyName("ReceiptId")] int? ReceiptId,
    [property: JsonPropertyName("SettlementAmount")] decimal? Amount,
    [property: JsonPropertyName("PayDate")] string? Date);
