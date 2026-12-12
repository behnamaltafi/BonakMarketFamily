using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Data;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Prevents native paths from bypassing a reserved or previously applied refund.</summary>
internal sealed class NativeOrderRefundGuard(SmartDbContext db) : IOrderRefundGuard
{
    public Task<bool> BlocksNativeRefundAsync(int orderId)
        => (from attempt in db.Set<PaymentAttempt>().AsNoTracking()
            join refund in db.Set<PaymentRefund>().AsNoTracking() on attempt.Id equals refund.PaymentAttemptId
            where attempt.OrderId == orderId &&
                (refund.HoldsReservation || refund.Status == PaymentRefundStatus.Applied)
            select refund.Id).AnyAsync();
}
