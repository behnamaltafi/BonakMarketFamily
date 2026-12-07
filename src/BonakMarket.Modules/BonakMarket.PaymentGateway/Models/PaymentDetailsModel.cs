using System;
using BonakMarket.Web.Modelling;

namespace BonakMarket.PaymentGateway.Models;

/// <summary>Read-only operational detail. Excludes credentials, authority, raw callback data and unverified reference values.</summary>
[LocalizedDisplay("Plugins.PaymentGateway.History.")]
public sealed class PaymentDetailsModel : ModelBase
{
    [LocalizedDisplay("*PaymentId")]
    public Guid PaymentId { get; set; }
    [LocalizedDisplay("*OrderId")]
    public int OrderId { get; set; }
    [LocalizedDisplay("*Provider")]
    public string Provider { get; set; }
    [LocalizedDisplay("*Amount")]
    public long Amount { get; set; }
    [LocalizedDisplay("*CurrencyCode")]
    public string CurrencyCode { get; set; }
    [LocalizedDisplay("*Status")]
    public int Status { get; set; }
    [LocalizedDisplay("*ApplicationStatus")]
    public int ApplicationStatus { get; set; }
    [LocalizedDisplay("*CreatedOnUtc")]
    public DateTime CreatedOnUtc { get; set; }
    [LocalizedDisplay("*UpdatedOnUtc")]
    public DateTime UpdatedOnUtc { get; set; }
    [LocalizedDisplay("*ConfirmationStartedOnUtc")]
    public DateTime? ConfirmationStartedOnUtc { get; set; }
    [LocalizedDisplay("*ConfirmationObservedOnUtc")]
    public DateTime? ConfirmationObservedOnUtc { get; set; }
    [LocalizedDisplay("*VerifiedOnUtc")]
    public DateTime? VerifiedOnUtc { get; set; }
    [LocalizedDisplay("*ReferenceId")]
    public string ReferenceId { get; set; }
    [LocalizedDisplay("Plugins.PaymentGateway.Reconciliation.ConfirmationResponseStatus")]
    public int? ConfirmationResponseStatus { get; set; }
    [LocalizedDisplay("Plugins.PaymentGateway.Reconciliation.HoldsReservation")]
    public bool HoldsReservation { get; set; }
}
