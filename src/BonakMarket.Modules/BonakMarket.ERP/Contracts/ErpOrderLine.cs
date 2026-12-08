#nullable enable
namespace BonakMarket.ERP.Contracts;

/// <summary>One order item; monetary values are in the explicitly confirmed ERP currency.</summary>
public sealed record ErpOrderLine(
    int ProductId,
    decimal Quantity,
    int? BatchNoId = null,
    string? Comment = null,
    decimal? UnitPrice = null,
    decimal? Discount1 = null,
    decimal? Discount2 = null,
    decimal? Discount3 = null,
    decimal? Addition1 = null,
    decimal? Addition2 = null,
    decimal? FreightAmount = null);
