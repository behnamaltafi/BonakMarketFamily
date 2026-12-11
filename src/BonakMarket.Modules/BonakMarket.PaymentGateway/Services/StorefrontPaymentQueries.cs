using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket;
using BonakMarket.Collections;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Data;
using BonakMarket.Core.Localization;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Models;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Read-only customer-scoped payment history using the native order and paging infrastructure.</summary>
public sealed class StorefrontPaymentQueries(SmartDbContext db, ILocalizationService localization = null)
{
    internal IQueryable<Order> OwnedOrders(int customerId, int storeId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(customerId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        return db.Set<Order>().AsNoTracking().Where(x => !x.Deleted)
            .ApplyStandardFilter(customerId, storeId);
    }

    private IQueryable<PaymentReadRow> OwnedAttempts(int customerId, int storeId)
        => from attempt in db.Set<PaymentAttempt>().AsNoTracking()
           join order in OwnedOrders(customerId, storeId) on attempt.OrderId equals order.Id
           where attempt.StoreId == storeId && attempt.OriginalCustomerId == customerId &&
               attempt.OriginalOrderGuid == order.OrderGuid
           select new PaymentReadRow
           {
               PaymentId = attempt.PublicId,
               OrderId = attempt.OrderId,
               Provider = attempt.ProviderSystemName,
               Amount = attempt.Amount,
               CurrencyCode = attempt.CurrencyCode,
               Status = attempt.Status,
               ApplicationStatus = attempt.ApplicationStatus,
               NativePaymentStatus = order.PaymentStatusId,
               CreatedOnUtc = attempt.CreatedOnUtc,
               UpdatedOnUtc = attempt.UpdatedOnUtc
           };

    internal Task<bool> OrderExistsAsync(int customerId, int storeId, int orderId, CancellationToken ct)
        => OwnedOrders(customerId, storeId).AnyAsync(x => x.Id == orderId, ct);

    internal async Task<PageDto<StorefrontPaymentDto>> ListAsync(int customerId, int storeId,
        int orderId, PageRequest paging, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(paging);
        // Reuse the storefront request limits and the same underlying native ToPagedList.
        var query = OwnedAttempts(customerId, storeId).Where(x => x.OrderId == orderId);
        if (paging is PaymentHistoryRequest filter)
        {
            if (!string.IsNullOrWhiteSpace(filter.Provider))
                query = query.Where(x => x.Provider == filter.Provider);
            if (!string.IsNullOrWhiteSpace(filter.Search))
            {
                var term = filter.Search.Trim();
                query = Guid.TryParse(term, out var paymentId)
                    ? query.Where(x => x.PaymentId == paymentId)
                    : query.Where(x => x.Provider.Contains(term));
            }
            if (filter.FromDateUtc.HasValue)
                query = query.Where(x => x.CreatedOnUtc >= filter.FromDateUtc.Value.UtcDateTime);
            if (filter.ToDateUtc.HasValue)
                query = query.Where(x => x.CreatedOnUtc < filter.ToDateUtc.Value.UtcDateTime);
            if (!string.IsNullOrWhiteSpace(filter.Status))
            {
                var status = filter.Status switch
                {
                    "created" => PaymentAttemptStatus.Created,
                    "initiating" => PaymentAttemptStatus.Initiating,
                    "awaiting_payment" => PaymentAttemptStatus.AwaitingPayment,
                    "verifying" => PaymentAttemptStatus.Verifying,
                    "succeeded" => PaymentAttemptStatus.Succeeded,
                    "failed" => PaymentAttemptStatus.Failed,
                    "cancelled" => PaymentAttemptStatus.Cancelled,
                    "expired" => PaymentAttemptStatus.Expired,
                    _ => PaymentAttemptStatus.Unknown
                };
                query = query.Where(x => x.Status == status);
            }
        }
        var ordered = paging is PaymentHistoryRequest { Sort: DateSort.Oldest }
            ? query.OrderBy(x => x.CreatedOnUtc).ThenBy(x => x.PaymentId)
            : query.OrderByDescending(x => x.CreatedOnUtc).ThenByDescending(x => x.PaymentId);
        var page = await ordered.ToPagedList(paging.Page - 1, paging.PageSize).LoadAsync(cancelToken: ct);
        return new PageDto<StorefrontPaymentDto>(page.Select(Map).ToList(),
            page.PageNumber, page.PageSize, page.TotalCount, page.TotalPages);
    }

    internal async Task<StorefrontPaymentDto> FindAsync(int customerId, int storeId, Guid paymentId,
        CancellationToken ct)
    {
        var row = await OwnedAttempts(customerId, storeId).SingleOrDefaultAsync(
            x => x.PaymentId == paymentId, ct);
        return row == null ? null : Map(row);
    }

    internal async Task<StorefrontPaymentDto> FindExistingAsync(int customerId, int storeId,
        int orderId, Guid key, CancellationToken ct)
    {
        // Do not expose the idempotency key in any response. Recheck ownership in the
        // final projection so a changed/deleted order cannot disclose its old payment.
        var ids = db.Set<PaymentAttempt>().AsNoTracking()
            .Where(x => x.OrderId == orderId && x.StoreId == storeId && x.IdempotencyKey == key)
            .Select(x => x.PublicId);
        var row = await OwnedAttempts(customerId, storeId).SingleOrDefaultAsync(
            x => x.OrderId == orderId && ids.Contains(x.PaymentId), ct);
        return row == null ? null : Map(row);
    }

    private StorefrontPaymentDto Map(PaymentReadRow row)
        => new(row.PaymentId, row.OrderId, row.Provider, row.Amount, row.CurrencyCode,
            row.Status switch
            {
                PaymentAttemptStatus.Created => "created",
                PaymentAttemptStatus.Initiating => "initiating",
                PaymentAttemptStatus.AwaitingPayment => "awaiting_payment",
                PaymentAttemptStatus.Verifying => "verifying",
                PaymentAttemptStatus.Succeeded => "succeeded",
                PaymentAttemptStatus.Failed => "failed",
                PaymentAttemptStatus.Cancelled => "cancelled",
                PaymentAttemptStatus.Expired => "expired",
                _ => "unknown"
            },
            row.ApplicationStatus switch
            {
                PaymentApplicationStatus.NotApplied => "not_applied",
                PaymentApplicationStatus.Applied => "applied",
                PaymentApplicationStatus.RequiresReview => "requires_review",
                _ => "unknown"
            },
            OrderStatusMapping.Payment(row.NativePaymentStatus, localization),
            row.NativePaymentStatus == (int)PaymentStatus.Paid,
            row.ApplicationStatus == PaymentApplicationStatus.RequiresReview ||
                row.Status is PaymentAttemptStatus.Unknown or PaymentAttemptStatus.Initiating or PaymentAttemptStatus.Verifying ||
                (row.Status == PaymentAttemptStatus.Succeeded && row.ApplicationStatus != PaymentApplicationStatus.Applied),
            row.CreatedOnUtc, row.UpdatedOnUtc,
            // Never replay or expose a bank handoff on a read/history response.
            null);

    private sealed class PaymentReadRow
    {
        public Guid PaymentId { get; set; }
        public int OrderId { get; set; }
        public string Provider { get; set; }
        public long Amount { get; set; }
        public string CurrencyCode { get; set; }
        public PaymentAttemptStatus Status { get; set; }
        public PaymentApplicationStatus ApplicationStatus { get; set; }
        public int NativePaymentStatus { get; set; }
        public DateTime CreatedOnUtc { get; set; }
        public DateTime UpdatedOnUtc { get; set; }
    }
}
