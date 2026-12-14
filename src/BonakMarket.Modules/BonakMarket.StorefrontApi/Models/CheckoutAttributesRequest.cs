#nullable enable
using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Full replacement of provisional list selections.</summary>
public sealed class CheckoutAttributesRequest
{
    [Range(1, int.MaxValue)] public int Revision { get; set; }
    [Required, StringLength(64, MinimumLength = 64)] public string ConfigurationRevision { get; set; } = "";
    [Required, MaxLength(StorefrontLimits.MaxVariantChoices)] public CheckoutAttributeChoice[] Choices { get; set; } = [];
}
