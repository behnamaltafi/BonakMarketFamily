#nullable enable
using System.Text.Json.Serialization;

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Outcome of one native cart addition requested from a saved list.</summary>
public sealed record SavedListCopyLineDto(int ItemId, int ProductId, string Status, string? Code, IReadOnlyList<string> Warnings)
{
    /// <summary>Persian display messages corresponding to warnings, in the same order.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? WarningMessages { get; init; }

    /// <summary>Persian display message for the stable code.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Message { get; init; }
}
