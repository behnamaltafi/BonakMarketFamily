#nullable enable
using System.Text.Json.Serialization;

namespace BonakMarket.ERP.Contracts;

/// <summary>Read-only ERP receipts projection. Monetary values remain in the source unit.</summary>
public sealed record ErpReceiptLine(
    [property: JsonPropertyName("ReceiptId")] int ReceiptId,
    [property: JsonPropertyName("ReceiptNo")] int Number,
    [property: JsonPropertyName("ReceiptDate")] string? Date,
    [property: JsonPropertyName("CustomerId")] int? CustomerId,
    [property: JsonPropertyName("RCashAmount")] decimal? CashAmount,
    [property: JsonPropertyName("RChequeAmount")] decimal? ChequeAmount,
    [property: JsonPropertyName("RCashDraftAmount")] decimal? DepositAmount);
