#nullable enable
namespace BonakMarket.StorefrontApi.Models;

public sealed record ReturnCreatedDto(int OrderId, IReadOnlyList<int> ReturnIds, IReadOnlyList<ReturnCaseDto> Items)
{
    public IReadOnlyList<string> Warnings { get; init; } = [];
}
