#nullable enable
using System.ComponentModel.DataAnnotations;
using BonakMarket.StorefrontApi.Models;

namespace BonakMarket.PaymentGateway.Models;

/// <summary>Filters the owned order's payment attempts by their public status, provider and creation time.</summary>
public sealed class PaymentHistoryRequest : DatedSearchPageRequest
{
    [EnumDataType(typeof(DateSort))] public DateSort Sort { get; set; }
    [StringLength(200)] public string? Provider { get; set; }
    [RegularExpression("^(created|initiating|awaiting_payment|verifying|succeeded|failed|cancelled|expired|unknown)$")]
    public string? Status { get; set; }
}
