#nullable enable
namespace BonakMarket.StorefrontApi.Models;

public sealed record ReturnCaseDto(int Id, int OrderItemId, int Quantity, string? ReasonForReturn,
    string? RequestedAction, string? CustomerComments, int StatusId, DateTime CreatedOnUtc)
{
    public OrderStatusDto Status { get; init; } = null!;
    public int? OrderId { get; init; }
    public int? ProductId { get; init; }
}
