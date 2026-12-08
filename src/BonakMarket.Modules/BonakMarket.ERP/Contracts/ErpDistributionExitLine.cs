#nullable enable
using System.Text.Json.Serialization;

namespace BonakMarket.ERP.Contracts;

/// <summary>ERP distribution exit report item; does not create an exit voucher.</summary>
public sealed record ErpDistributionExitLine(
    [property: JsonPropertyName("Id")] int ProductId,
    [property: JsonPropertyName("DistNoList")] string? DistributionNumbers,
    [property: JsonPropertyName("GoodsName")] string? ProductName,
    [property: JsonPropertyName("TotalQty")] decimal? Quantity);
