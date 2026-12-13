using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Last observed revision for a close or reopen operation.</summary>
public sealed class FeedbackStateRequest
{
    [Range(1, int.MaxValue)] public int Revision { get; set; }
}
