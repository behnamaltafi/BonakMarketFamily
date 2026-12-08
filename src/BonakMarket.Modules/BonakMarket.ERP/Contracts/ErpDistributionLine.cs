#nullable enable
using System.Text.Json.Serialization;

namespace BonakMarket.ERP.Contracts;

/// <summary>Read-only ERP distributions projection. Monetary values remain in the source unit.</summary>
public sealed record ErpDistributionLine(
    [property: JsonPropertyName("DistNo")] int DistributionNumber,
    [property: JsonPropertyName("SaleRef")] int? InvoiceId,
    [property: JsonPropertyName("SaleNo")] int? InvoiceNumber,
    [property: JsonPropertyName("SaleVocherNo")] int? VoucherNumber,
    [property: JsonPropertyName("AccYear")] int? FiscalYear,
    [property: JsonPropertyName("DriverName")] string? DriverName,
    [property: JsonPropertyName("TruckName")] string? VehicleName);
