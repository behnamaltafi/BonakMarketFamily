using System.ComponentModel.DataAnnotations;
using BonakMarket.ERP.Domain;
using BonakMarket.Web.Modelling;

namespace BonakMarket.ERP.Models;

/// <summary>Admin policy and existing schedule for exact-customer rates.</summary>
[LocalizedDisplay("Plugins.ERP.ContractPricing.Fields.")]
public sealed class ContractPricingModel
{
    public int Id { get; set; }
    public Guid ConfigurationVersion { get; set; }
    public Guid? RouteRevision { get; set; }
    [LocalizedDisplay("*Enabled")]
    public bool Enabled { get; set; }
    [LocalizedDisplay("*StoreId")]
    [Range(1, int.MaxValue)] public int? StoreId { get; set; }
    [LocalizedDisplay("*SemanticsVerified")]
    public bool SemanticsVerified { get; set; }
    [LocalizedDisplay("*NativeFallbackApproved")]
    public bool NativeFallbackApproved { get; set; }
    [LocalizedDisplay("*IncludesTax")]
    public bool? IncludesTax { get; set; }
    [LocalizedDisplay("*DateCalendar")]
    [MaxLength(20)] public string DateCalendar { get; set; }
    [LocalizedDisplay("*BusinessTimeZone")]
    [MaxLength(100)] public string BusinessTimeZone { get; set; }
    [LocalizedDisplay("*MaxAgeMinutes")]
    [Range(1, 10080)] public int MaxAgeMinutes { get; set; } = 1440;
    [LocalizedDisplay("*IntervalMinutes")]
    [Range(1, 10080)] public int IntervalMinutes { get; set; } = 60;
    [LocalizedDisplay("*BatchSize")]
    [Range(1, 10)] public int BatchSize { get; set; } = 5;
    public string ConnectionName { get; set; }
    public string CompanyCode { get; set; }
    public string SourceCode { get; set; }
    public string PriceCurrencyCode { get; set; }
    public int? NativeSmallestUnitId { get; set; }
    public string ErpSmallestUnitName { get; set; }
    public int? NativePackUnitId { get; set; }
    public string ErpPackUnitName { get; set; }
    public bool OtherConnectionEnabled { get; set; }
    public bool ConnectionEnabled { get; set; }
    public IReadOnlyList<ContractPricingStore> Stores { get; set; } = [];
    public IReadOnlyList<ErpSyncRun> Runs { get; set; } = [];
}

