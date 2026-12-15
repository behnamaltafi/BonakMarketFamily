#nullable enable
namespace BonakMarket.StorefrontApi.Models;

public sealed record CheckoutConfirmationDto(Guid SessionId, string Status, int? OrderId,
    string? OrderNumber, OrderStatusDto? PaymentStatus, bool RequiresReconciliation)
{
    /// <summary>Recover from the durable placement result; never infer payment success from placement.</summary>
    public string NextAction => RequiresReconciliation ? "pollConfirmation" :
        Status == "placed" && OrderId.HasValue ? "viewOrder" : "restartCheckout";
}
