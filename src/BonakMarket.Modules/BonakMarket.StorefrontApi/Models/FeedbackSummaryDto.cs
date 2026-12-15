#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>Private ticket header; no staff or internal customer identifiers.</summary>
public sealed record FeedbackSummaryDto(int Id, string Subject, int Type, int Status, int? OrderId,
    int Revision, DateTime CreatedOnUtc, DateTime UpdatedOnUtc, DateTime? ClosedOnUtc);
