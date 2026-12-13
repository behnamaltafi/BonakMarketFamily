#nullable enable
using System.ComponentModel.DataAnnotations;
using BonakMarket.Core.Messaging;

namespace BonakMarket.StorefrontApi.Models;

/// <summary>New private conversation. Reuse the same request key after an ambiguous response.</summary>
public sealed class FeedbackCreateRequest
{
    [Required] public Guid RequestKey { get; set; }
    [Required, StringLength(CustomerFeedback.SubjectLimit)] public string Subject { get; set; } = "";
    [Range(1, 6)] public int Type { get; set; }
    [Range(1, int.MaxValue)] public int? OrderId { get; set; }
    [Required, StringLength(CustomerFeedback.MessageLimit)] public string Message { get; set; } = "";
}
