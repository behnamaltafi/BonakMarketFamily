#nullable enable

using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Versioned checkout selection of a materialized delivery window.</summary>
public sealed class CheckoutDeliverySlotRequest
{
    [Range(1, int.MaxValue)] public int Revision { get; set; }
    [Range(1, int.MaxValue)] public int DeliverySlotId { get; set; }
}
