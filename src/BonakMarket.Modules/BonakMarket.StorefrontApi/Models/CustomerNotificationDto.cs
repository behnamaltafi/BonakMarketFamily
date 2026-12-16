#nullable enable
using System.Text.Json.Serialization;
namespace BonakMarket.StorefrontApi.Models;

/// <summary>Localized private customer milestone, with its first-read timestamp.</summary>
public sealed record CustomerNotificationDto(int Id, string Type, string Title, string Message,
    DateTime CreatedOnUtc, DateTime? ReadOnUtc, int? OrderId)
{
    /// <summary>Product to open for a product notification. Omitted on existing order responses.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ProductId { get; init; }

    /// <summary>Saved list to open for a saved-list notification.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ShoppingListId { get; init; }

    /// <summary>Saved selection that was observed.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ShoppingListItemId { get; init; }
}
