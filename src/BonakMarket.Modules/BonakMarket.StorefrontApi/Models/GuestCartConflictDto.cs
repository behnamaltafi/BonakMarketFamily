#nullable enable
using System.Text.Json.Serialization;
namespace BonakMarket.StorefrontApi.Models;

public sealed record GuestCartConflictDto(int ItemId, int ProductId, string Code)
{
    /// <summary>Persian display message for the stable code.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Message { get; init; }
}
