using System.ComponentModel.DataAnnotations;
using BonakMarket.ERP.Domain;
using BonakMarket.Web.Modelling;

namespace BonakMarket.ERP.Models;
[LocalizedDisplay("Plugins.ERP.Fields.")]
public sealed class OperationModel
{
    [LocalizedDisplay("*CompanyCode")]
    [Required, MaxLength(80)] public string CompanyCode { get; set; }
    [LocalizedDisplay("*Operation")]
    [Required, MaxLength(40)] public string Operation { get; set; } = "Products";
    [LocalizedDisplay("*ConnectionId")]
    public int ConnectionId { get; set; }
    [LocalizedDisplay("*Enabled")]
    public bool Enabled { get; set; }
    [LocalizedDisplay("*ScheduleEnabled")]
    public bool ScheduleEnabled { get; set; }
    [LocalizedDisplay("*IntervalMinutes")]
    [Range(1, 10080)] public int IntervalMinutes { get; set; } = 60;
    [LocalizedDisplay("*BatchSize")]
    [Range(1, 100)] public int BatchSize { get; set; } = 100;
}
public sealed record OperationsModel(IReadOnlyList<ErpOperationConfiguration> Routes, IReadOnlyList<ErpConnectionListItem> Connections, string[] Operations);
