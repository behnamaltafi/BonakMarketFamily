#nullable enable
using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Identifies a native list option; never carries a price or arbitrary attribute text.</summary>
public sealed class CheckoutAttributeChoice
{
    [Range(1, int.MaxValue)] public int AttributeId { get; set; }
    [Range(1, int.MaxValue)] public int ValueId { get; set; }
}
