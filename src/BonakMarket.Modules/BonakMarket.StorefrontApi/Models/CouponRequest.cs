using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

public sealed class CouponRequest
{
    [Required, StringLength(200)] public string Code { get; set; }
}
