#nullable enable

namespace BonakMarket.Core.Checkout.Orders;

/// <summary>Optional module policy that prevents native refunds from bypassing a financial workflow.</summary>
public interface IOrderRefundGuard
{
    /// <summary>Returns true if an order has a conflicting financial operation or owned refund history.</summary>
    Task<bool> BlocksNativeRefundAsync(int orderId);
}
