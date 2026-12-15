using System;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.Web.Modelling;

namespace BonakMarket.PaymentGateway.Models;

/// <summary>Refund history without secrets or raw bank response bodies.</summary>
[LocalizedDisplay("Plugins.PaymentGateway.Refund.")]
public sealed class PaymentRefundRowModel : ModelBase
{
    [LocalizedDisplay("*RefundId")] public Guid RefundId { get; set; }
    [LocalizedDisplay("*Revision")] public Guid Revision { get; set; }
    [LocalizedDisplay("*BankRequestId")] public long BankRequestId { get; set; }
    [LocalizedDisplay("*Amount")] public long Amount { get; set; }
    [LocalizedDisplay("*Status")] public PaymentRefundStatus Status { get; set; }
    [LocalizedDisplay("*BankStatus")] public int? BankStatus { get; set; }
    [LocalizedDisplay("*Tracking")] public string Tracking { get; set; }
    [LocalizedDisplay("*Evidence")] public string Evidence { get; set; }
    [LocalizedDisplay("*CreatedBy")] public int CreatedBy { get; set; }
    [LocalizedDisplay("*SubmittedBy")] public int? SubmittedBy { get; set; }
    [LocalizedDisplay("*ReviewedBy")] public int? ReviewedBy { get; set; }
    [LocalizedDisplay("*CreatedOn")] public DateTime CreatedOn { get; set; }
    [LocalizedDisplay("*UpdatedOn")] public DateTime UpdatedOn { get; set; }
    [LocalizedDisplay("*CanReview")] public bool CanReview { get; set; }
}
