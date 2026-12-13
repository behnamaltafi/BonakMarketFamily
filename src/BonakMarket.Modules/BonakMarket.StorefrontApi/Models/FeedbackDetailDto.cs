#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>Conversation header and one page of its messages.</summary>
public sealed record FeedbackDetailDto(FeedbackSummaryDto Feedback, PageDto<FeedbackMessageDto> Messages);
