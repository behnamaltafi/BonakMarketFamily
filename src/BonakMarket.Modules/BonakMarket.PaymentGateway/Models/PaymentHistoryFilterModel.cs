using System;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.Web.Modelling;

namespace BonakMarket.PaymentGateway.Models;

/// <summary>Explicit bounded native grid search fields; no arbitrary dynamic filter expression.</summary>
[LocalizedDisplay("Plugins.PaymentGateway.History.")]
public sealed class PaymentHistoryFilterModel : ModelBase
{
    [LocalizedDisplay("*OrderId")]
    public int? OrderId { get; set; }
    [LocalizedDisplay("*PaymentId")]
    public Guid? PaymentId { get; set; }
    [LocalizedDisplay("*Status")]
    public int? Status { get; set; }
    [LocalizedDisplay("*FromUtc")]
    public DateTime? FromUtc { get; set; }
    [LocalizedDisplay("*ToUtc")]
    public DateTime? ToUtc { get; set; }

    internal bool IsValid() => OrderId is not <= 0 && PaymentId != Guid.Empty &&
        (!Status.HasValue || Enum.IsDefined((PaymentAttemptStatus)Status.Value)) &&
        !(FromUtc > ToUtc);
}
