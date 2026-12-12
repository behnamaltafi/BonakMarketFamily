#nullable enable

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Outcome of one native cart addition requested from a saved list.</summary>
public sealed record SavedListCopyLineDto(int ItemId, int ProductId, string Status, string? Code, IReadOnlyList<string> Warnings);
