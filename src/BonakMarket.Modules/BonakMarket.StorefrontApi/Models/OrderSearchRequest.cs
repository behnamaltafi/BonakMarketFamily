using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

public sealed class OrderSearchRequest : DatedSearchPageRequest
{
    [EnumDataType(typeof(OrderSort))] public OrderSort Sort { get; set; }
    [StringLength(5)] public string CurrencyCode { get; set; }
    public decimal? MinTotal { get; set; }
    public decimal? MaxTotal { get; set; }

    public override IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        foreach (var error in base.Validate(context)) yield return error;
        if (MinTotal < 0 || MaxTotal < 0 || MinTotal > MaxTotal)
            yield return new ValidationResult("Invalid order total range.", new[] { nameof(MinTotal), nameof(MaxTotal) });
        if ((MinTotal.HasValue || MaxTotal.HasValue || Sort is OrderSort.TotalAsc or OrderSort.TotalDesc) && string.IsNullOrWhiteSpace(CurrencyCode))
            yield return new ValidationResult("Historical currency code is required for total filters or sorting.", new[] { nameof(CurrencyCode) });
    }

    public int? OrderStatusId { get; set; }
    public int? PaymentStatusId { get; set; }
    public int? ShippingStatusId { get; set; }
}
