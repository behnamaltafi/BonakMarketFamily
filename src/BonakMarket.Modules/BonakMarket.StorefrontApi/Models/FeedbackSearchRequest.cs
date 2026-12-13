using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Optional conversation status and order filters with native paging.</summary>
public sealed class FeedbackSearchRequest : PageRequest
{
    [Range(1, 3)] public int? Status { get; set; }
    [Range(1, int.MaxValue)] public int? OrderId { get; set; }
}
