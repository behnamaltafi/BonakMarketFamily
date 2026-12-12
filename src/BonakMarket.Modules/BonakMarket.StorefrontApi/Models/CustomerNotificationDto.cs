#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>Localized private order milestone, with its first-read timestamp.</summary>
public sealed record CustomerNotificationDto(int Id, string Type, string Title, string Message,
    DateTime CreatedOnUtc, DateTime? ReadOnUtc, int? OrderId);
