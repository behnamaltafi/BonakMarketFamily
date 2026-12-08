using System.ComponentModel.DataAnnotations;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Models;

/// <summary>Company stock route switches and existing connection stock policy.</summary>
public sealed class InventorySettingsModel
{
    public int Id { get; set; }
    public Guid ConfigurationVersion { get; set; }
    public Guid? DraftRevision { get; set; }
    public Guid? LiveRevision { get; set; }
    public bool EnableDraft { get; set; }
    public bool EnableLive { get; set; }
    public bool StockInSmallestUnitVerified { get; set; }
    [Range(0, int.MaxValue)] public int? StockWarehouseId { get; set; }
    [Range(1, 10080)] public int MaxSnapshotAgeMinutes { get; set; } = 1440;
    [Range(1, 10080)] public int IntervalMinutes { get; set; } = 60;
    [Range(1, 100)] public int BatchSize { get; set; } = 100;
    public string CompanyCode { get; set; }
    public string SourceCode { get; set; }
    public string ConnectionName { get; set; }
    public int? NativeSmallestUnitId { get; set; }
    public string ErpSmallestUnitName { get; set; }
    public int? NativePackUnitId { get; set; }
    public string ErpPackUnitName { get; set; }
    public IReadOnlyList<ErpOperationConfiguration> Routes { get; set; } = [];
}
