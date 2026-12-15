using System;
using System.Collections.Generic;
using BonakMarket.Web.Modelling;

namespace BonakMarket.PaymentGateway.Models;

/// <summary>Read-only refund administration projection and controls.</summary>
[LocalizedDisplay("Plugins.PaymentGateway.Refund.")]
public sealed class PaymentRefundPageModel : ModelBase
{
    [LocalizedDisplay("*PaymentId")] public Guid PaymentId { get; set; }
    [LocalizedDisplay("*OrderId")] public int OrderId { get; set; }
    [LocalizedDisplay("*Amount")] public long Amount { get; set; }
    [LocalizedDisplay("*Remaining")] public long Remaining { get; set; }
    [LocalizedDisplay("*CanCreate")] public bool CanCreate { get; set; }
    [LocalizedDisplay("*CanSubmit")] public bool CanSubmit { get; set; }
    [LocalizedDisplay("*CanManage")] public bool CanManage { get; set; }
    [LocalizedDisplay("*Key")] public Guid Key { get; set; }
    [LocalizedDisplay("*Page")] public int Page { get; set; }
    [LocalizedDisplay("*HasNext")] public bool HasNext { get; set; }
    [LocalizedDisplay("*Rows")] public IReadOnlyList<PaymentRefundRowModel> Rows { get; set; } = [];
}
