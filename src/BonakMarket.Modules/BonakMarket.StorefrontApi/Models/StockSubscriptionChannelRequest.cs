#nullable enable
using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Explicitly selects one channel for a stock notification request.</summary>
public sealed class StockSubscriptionChannelRequest
{
    /// <summary>email, in_app or sms.</summary>
    [Required, StringLength(16)]
    public string? Channel { get; set; }
}
