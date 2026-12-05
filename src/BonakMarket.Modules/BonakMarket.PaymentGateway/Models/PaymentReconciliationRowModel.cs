using System;
using BonakMarket.Web.Modelling;

namespace BonakMarket.PaymentGateway.Models;

/// <summary>Operational metadata only. No raw bank token, credentials, or customer data.</summary>
[LocalizedDisplay("Plugins.PaymentGateway.Reconciliation.")]
public sealed class PaymentReconciliationRowModel : EntityModelBase
{
    [LocalizedDisplay("*PaymentId")]
    public string DetailsUrl { get; set; }
    [LocalizedDisplay("*PaymentId")]
    public Guid PaymentId { get; set; }
    [LocalizedDisplay("*OrderId")]
    public int OrderId { get; set; }
    [LocalizedDisplay("*Provider")]
    public string Provider { get; set; }
    [LocalizedDisplay("*Provider")]
    public string ProviderLabel { get; set; }
    [LocalizedDisplay("*Amount")]
    public long Amount { get; set; }
    [LocalizedDisplay("*CurrencyCode")]
    public string CurrencyCode { get; set; }
    [LocalizedDisplay("*Reason")]
    public string Reason { get; set; }
    [LocalizedDisplay("*Reason")]
    public string ReasonLabel { get; set; }
    [LocalizedDisplay("*UpdatedOnUtc")]
    public DateTime UpdatedOnUtc { get; set; }
    [LocalizedDisplay("*ConfirmationResponseStatus")]
    public int? ConfirmationResponseStatus { get; set; }
    [LocalizedDisplay("*ConfirmationReportedAmount")]
    public long? ConfirmationReportedAmount { get; set; }
    [LocalizedDisplay("*HoldsReservation")]
    public bool HoldsReservation { get; set; }
}
