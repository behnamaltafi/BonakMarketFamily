using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Replaces all alert preferences; omitted values are invalid.</summary>
public sealed class SavedListNotificationPreferencesRequest
{
    [Required]
    public bool? BackInStock { get; set; }

    [Required]
    public bool? PriceDrop { get; set; }

    [Required]
    public bool? Discount { get; set; }
}
