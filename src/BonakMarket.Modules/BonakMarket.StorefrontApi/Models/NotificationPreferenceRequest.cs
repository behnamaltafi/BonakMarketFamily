using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Replaces one explicit notification preference.</summary>
public sealed class NotificationPreferenceRequest
{
    [Required]
    public bool? Enabled { get; set; }
}
