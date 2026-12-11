#nullable enable

namespace BonakMarket.ERP.Contracts;

/// <summary>Explicit approval of customer-specific price interpretation for one native store.</summary>
public sealed class ErpContractPricingSettings
{
    public bool Enabled { get; set; }
    public int? StoreId { get; set; }
    public bool SemanticsVerified { get; set; }
    public bool NativeFallbackApproved { get; set; }
    public bool? IncludesTax { get; set; }
    public string? DateCalendar { get; set; }
    public string? BusinessTimeZone { get; set; }
    public int MaxAgeMinutes { get; set; } = 1440;
}
