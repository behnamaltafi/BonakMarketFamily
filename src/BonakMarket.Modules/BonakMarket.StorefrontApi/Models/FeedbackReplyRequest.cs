#nullable enable
using System.ComponentModel.DataAnnotations;
using BonakMarket.Core.Messaging;

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Plain-text reply against the last observed ticket revision.</summary>
public sealed class FeedbackReplyRequest
{
    [Range(1, int.MaxValue)] public int Revision { get; set; }
    [Required, StringLength(CustomerFeedback.MessageLimit)] public string Message { get; set; } = "";
}
