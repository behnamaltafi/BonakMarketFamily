#nullable enable
namespace BonakMarket.ERP.Contracts;

/// <summary>Explicit connection-level mapping of verified ERP and native sale units.</summary>
public sealed class ErpCatalogApplicationSettings
{
    public bool EnablePublicPriceSync { get; set; }
    public bool EnableDraftStockSync { get; set; }
    /// <summary>Allow published stock reductions only, never automatic replenishment.</summary>
    public bool EnableLiveStockSync { get; set; }
    public bool PublicPricePerSmallestUnitVerified { get; set; }
    public bool StockInSmallestUnitVerified { get; set; }
    public bool? PublicPriceIncludesTax { get; set; }
    public int? NativeSmallestUnitId { get; set; }
    public string? ErpSmallestUnitName { get; set; }
    public int? NativePackUnitId { get; set; }
    public string? ErpPackUnitName { get; set; }
    public int? StockWarehouseId { get; set; }
    public int MaxSnapshotAgeMinutes { get; set; } = 1440;
}
