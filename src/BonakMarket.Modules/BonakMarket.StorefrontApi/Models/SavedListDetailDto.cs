#nullable enable

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Purchase plan details with a paginated selection collection.</summary>
public sealed record SavedListDetailDto(SavedListSummaryDto List, PageDto<SavedListItemDto> Items);
