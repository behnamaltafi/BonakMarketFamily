#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.PaymentGateway.Models;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Store-scoped refund administration. The caller must enforce native order/payment permissions.</summary>
public interface IPaymentRefundService
{
    Task<PaymentRefundPageModel?> GetPageAsync(int storeId, Guid paymentId, int page, int actorId, CancellationToken ct);
    Task<bool> CreateAsync(int storeId, Guid paymentId, Guid key, long amount, int actorId, CancellationToken ct);
    Task<bool> CancelAsync(int storeId, Guid paymentId, Guid refundId, Guid revision, int actorId, CancellationToken ct);
    Task<bool> SubmitAsync(int storeId, Guid paymentId, Guid refundId, Guid revision, int actorId, CancellationToken ct);
    Task<bool> ReviewAsync(int storeId, Guid paymentId, Guid refundId, Guid revision, long bankRequestId,
        long amount, bool completed, string? tracking, string evidence, int actorId, CancellationToken ct);
}
