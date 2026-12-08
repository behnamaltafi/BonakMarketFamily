#nullable enable

namespace BonakMarket.ERP.Contracts;

/// <summary>Explicit store-specific authorization of automatic ERP effects for newly applied payments.</summary>
public sealed class ErpPaymentAutomationSettings
{
    public bool Enabled { get; set; }
    public bool EnableReceipt { get; set; }
    /// <summary>Finance approved verified gateway capture as an accounting receipt in the mapped clearing account, not proof of bank deposit.</summary>
    public bool GatewayCaptureAccountingApproved { get; set; }
    public bool SaleUnitsAndDefaultsVerified { get; set; }
    public DateTimeOffset? ApprovedFromUtc { get; set; }
    public string? CompanyCode { get; set; }
    public string? SourceCode { get; set; }
    public string? BusinessTimeZone { get; set; }
    public Guid? MerchantAccountId { get; set; }
    public int? BankAccountId { get; set; }
    public string? ReceiptCurrencyCode { get; set; }
}
