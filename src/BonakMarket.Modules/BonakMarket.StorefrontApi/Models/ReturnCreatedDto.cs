#nullable enable
using System.Text.Json.Serialization;
namespace BonakMarket.StorefrontApi.Models;

public sealed record ReturnCreatedDto(int OrderId, IReadOnlyList<int> ReturnIds, IReadOnlyList<ReturnCaseDto> Items)
{
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>Persian display messages corresponding to warnings, in the same order.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? WarningMessages { get; init; }
}
