using System;
using BonakMarket.Web.Modelling;

namespace BonakMarket.PaymentGateway.Models;

/// <summary>Administrative transaction metadata; no payment tokens, credentials or card/customer data.</summary>
[LocalizedDisplay("Plugins.PaymentGateway.History.")]
public sealed class PaymentHistoryRowModel : EntityModelBase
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
    [LocalizedDisplay("*Status")]
    public int Status { get; set; }
    [LocalizedDisplay("*Status")]
    public string StatusLabel { get; set; }
    [LocalizedDisplay("*ApplicationStatus")]
    public int ApplicationStatus { get; set; }
    [LocalizedDisplay("*ApplicationStatus")]
    public string ApplicationStatusLabel { get; set; }
    [LocalizedDisplay("*CreatedOnUtc")]
    public DateTime CreatedOnUtc { get; set; }
    [LocalizedDisplay("*UpdatedOnUtc")]
    public DateTime UpdatedOnUtc { get; set; }
}
