#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>One immutable plain-text conversation message.</summary>
public sealed record FeedbackMessageDto(int Id, bool IsStaff, string Message, DateTime CreatedOnUtc);
