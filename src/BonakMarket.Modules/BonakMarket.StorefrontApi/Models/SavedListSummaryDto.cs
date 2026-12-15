#nullable enable

namespace BonakMarket.StorefrontApi.Models;

/// <summary>A private purchase plan and its number of distinct selections.</summary>
public sealed record SavedListSummaryDto(int Id, string Name, int ItemCount, DateTime CreatedOnUtc, DateTime UpdatedOnUtc);
