using System;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Data;
using BonakMarket.Core.Stores;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Models;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>One committed financial intent before bank I/O; no retry or automatic terminal inference.</summary>
internal sealed class PaymentRefundService(SmartDbContext db, BehpardakhtConfigurationService configurations,
    BehpardakhtClient bank, IOrderProcessingService orders, ICurrencyService currencies, IStoreContext stores)
    : IPaymentRefundService
{
    private const int PageSize = 25;
    private static readonly TimeSpan StaleSubmissionAge = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(15);

    public async Task<PaymentRefundPageModel> GetPageAsync(int storeId, Guid paymentId, int page, int actorId, CancellationToken ct)
    {
        var attempt = await ReadAttemptAsync(storeId, paymentId, ct);
        if (attempt == null)
        {
            return null;
        }

        page = Math.Clamp(page, 1, 100000);
        var order = await ReadOrderAsync(attempt, false, ct);
        var query = db.Set<PaymentRefund>().AsNoTracking().Where(x => x.PaymentAttemptId == attempt.Id);
        long applied = await AppliedAmountAsync(attempt.Id, ct);
        bool hasActive = await query.AnyAsync(x => x.HoldsReservation, ct);
        var rows = await query.OrderByDescending(x => x.Id).Skip((page - 1) * PageSize).Take(PageSize + 1).ToListAsync(ct);
        bool canCreate = !hasActive && PaymentRefundPolicy.CanReserve(attempt, order, applied, 1);
        bool canSubmit = false;
        if (PaymentRefundPolicy.MatchesPaidOrder(attempt, order) && IsNativeScope(storeId))
        {
            try
            {
                canSubmit = (await ReadCredentialsAsync(attempt, ct))?.RefundContractConfirmed == true;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Missing original credentials cannot authorize a refund.
            }
        }

        var now = DateTime.UtcNow;
        return new PaymentRefundPageModel
        {
            PaymentId = paymentId,
            OrderId = attempt.OrderId,
            Amount = attempt.Amount,
            Remaining = PaymentRefundPolicy.MatchesPaidOrder(attempt, order) && order.RefundedAmount == applied
                ? Math.Max(0, attempt.Amount - applied) : 0,
            CanCreate = canCreate,
            CanSubmit = canSubmit,
            Key = Guid.NewGuid(),
            Page = page,
            HasNext = rows.Count > PageSize,
            Rows = rows.Take(PageSize).Select(x => new PaymentRefundRowModel
            {
                RefundId = x.PublicId, Revision = x.Revision, BankRequestId = x.BankRequestId, Amount = x.Amount,
                Status = x.Status, BankStatus = x.BankStatus, Tracking = x.TrackingReference, Evidence = x.EvidenceReference,
                CreatedBy = x.CreatedBy, SubmittedBy = x.SubmittedBy, ReviewedBy = x.ReviewedBy,
                CreatedOn = x.CreatedOnUtc, UpdatedOn = x.UpdatedOnUtc,
                CanReview = IsNativeScope(storeId) && CanReview(x, actorId, now)
            }).ToArray()
        };
    }

    public async Task<bool> CreateAsync(int storeId, Guid paymentId, Guid key, long amount, int actorId, CancellationToken ct)
    {
        if (!IsIndependentScope() || key == Guid.Empty || actorId <= 0 || amount <= 0)
        {
            return false;
        }

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var attempt = await ReadAttemptAsync(storeId, paymentId, ct);
            if (attempt == null)
            {
                return false;
            }

            var existing = await db.Set<PaymentRefund>().AsNoTracking().SingleOrDefaultAsync(
                x => x.PaymentAttemptId == attempt.Id && x.IdempotencyKey == key, ct);
            if (existing != null)
            {
                return existing.Amount == amount && existing.CreatedBy == actorId;
            }

            var order = await ReadOrderAsync(attempt, false, ct);
            long applied = await AppliedAmountAsync(attempt.Id, ct);
            if (!PaymentRefundPolicy.CanReserve(attempt, order, applied, amount) ||
                await db.Set<PaymentRefund>().AnyAsync(x => x.PaymentAttemptId == attempt.Id && x.HoldsReservation, ct))
            {
                return false;
            }

            var refund = new PaymentRefund(attempt.Id, key, amount, applied, actorId, DateTime.UtcNow);
            db.Set<PaymentRefund>().Add(refund);
            await SaveAndCheckAsync(refund, ct);
            await tx.CommitAsync(ct);
            return true;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    public async Task<bool> CancelAsync(int storeId, Guid paymentId, Guid refundId, Guid revision, int actorId, CancellationToken ct)
    {
        if (!IsIndependentScope() || actorId <= 0)
        {
            return false;
        }

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var attempt = await ReadAttemptAsync(storeId, paymentId, ct);
            var refund = await ReadRefundAsync(attempt, refundId, revision, ct);
            if (refund?.Status != PaymentRefundStatus.Draft)
            {
                return false;
            }

            refund.CancelDraft(actorId, DateTime.UtcNow);
            await SaveAndCheckAsync(refund, ct);
            await tx.CommitAsync(ct);
            return true;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    public async Task<bool> SubmitAsync(int storeId, Guid paymentId, Guid refundId, Guid revision, int actorId, CancellationToken ct)
    {
        if (!IsIndependentScope() || !IsNativeScope(storeId) || actorId <= 0)
        {
            return false;
        }

        PaymentAttempt attempt;
        PaymentRefund refund;
        BehpardakhtCredentials credential;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            try
            {
                attempt = await ReadAttemptAsync(storeId, paymentId, ct);
                refund = await ReadRefundAsync(attempt, refundId, revision, ct);
                if (refund?.Status != PaymentRefundStatus.Draft)
                {
                    return false;
                }

                var order = await ReadOrderAsync(attempt, false, ct);
                long applied = await AppliedAmountAsync(attempt.Id, ct);
                if (!PaymentRefundPolicy.CanReserve(attempt, order, applied, refund.Amount) ||
                    refund.NativeRefundedBefore != applied)
                {
                    return false;
                }

                try
                {
                    credential = await ReadCredentialsAsync(attempt, ct);
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    return false;
                }
                if (credential?.RefundContractConfirmed != true)
                {
                    return false;
                }

                refund.BeginSubmission(actorId, DateTime.UtcNow);
                await SaveAndCheckAsync(refund, ct);
                await tx.CommitAsync(ct);
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }

        // If commit fails or is uncertain, control never reaches the bank. Do not retry
        // this request ID, even if the response or the subsequent observation is lost.
        BehpardakhtRefundSubmission result = null;
        try
        {
            result = await bank.SubmitRefundAsync(attempt, credential, refund.BankRequestId, refund.Amount, ct);
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(CleanupTimeout);
            await ObserveAsync(refund, result, cleanup.Token);
        }

        return true;
    }

    public async Task<bool> ReviewAsync(int storeId, Guid paymentId, Guid refundId, Guid revision, long bankRequestId,
        long amount, bool completed, string tracking, string evidence, int actorId, CancellationToken ct)
    {
        if (!IsIndependentScope() || !IsNativeScope(storeId) || actorId <= 0 ||
            !PaymentRefund.IsEvidenceReference(evidence))
        {
            return false;
        }

        tracking = string.IsNullOrWhiteSpace(tracking) ? null : tracking.Trim();
        if ((completed || tracking != null) && !PaymentRefund.IsTrackingReference(tracking))
        {
            return false;
        }

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var attempt = await ReadAttemptAsync(storeId, paymentId, ct);
            var refund = await ReadRefundAsync(attempt, refundId, revision, ct);
            if (refund == null || !CanReview(refund, actorId, DateTime.UtcNow) ||
                refund.BankRequestId != bankRequestId || refund.Amount != amount ||
                (refund.TrackingReference != null && refund.TrackingReference != tracking) ||
                (tracking != null && await db.Set<PaymentRefund>().AsNoTracking().AnyAsync(
                    x => x.Id != refund.Id && x.TrackingReference == tracking, ct)))
            {
                return false;
            }

            var order = await ReadOrderAsync(attempt, true, ct);
            long applied = await AppliedAmountAsync(attempt.Id, ct);
            if (!PaymentRefundPolicy.CanReserve(attempt, order, applied, refund.Amount) ||
                refund.NativeRefundedBefore != applied)
            {
                // Native manual refund, amount edit, or other writer: no double accounting.
                return false;
            }

            refund.Resolve(completed, tracking, evidence, actorId, DateTime.UtcNow);
            if (completed)
            {
                // Use the native offline bookkeeping only AFTER independent bank confirmation.
                // This does not make a second PSP call. It preserves native notes/order rules.
                if (applied == 0 && amount == attempt.Amount)
                {
                    await orders.RefundOfflineAsync(order);
                }
                else
                {
                    await orders.PartiallyRefundOfflineAsync(order, amount);
                    // Native partial refund always sets PartiallyRefunded, including exact
                    // remaining balance. Normalize that edge within this same transaction.
                    if (applied + amount == attempt.Amount)
                    {
                        order.PaymentStatus = PaymentStatus.Refunded;
                    }
                }

                var expectedStatus = applied + amount == attempt.Amount ? PaymentStatus.Refunded : PaymentStatus.PartiallyRefunded;
                if (order.RefundedAmount != applied + amount || order.PaymentStatus != expectedStatus)
                {
                    throw new InvalidOperationException("Native refund did not apply the expected amount.");
                }

                await SaveAndCheckAsync(refund, ct);
                if (!await db.Set<Order>().AsNoTracking().AnyAsync(x => x.Id == order.Id &&
                    x.StoreId == storeId && x.RefundedAmount == applied + amount &&
                    x.PaymentStatusId == (int)expectedStatus, ct))
                {
                    throw new InvalidOperationException("Native refund and ledger must commit together.");
                }
            }
            else
            {
                // Operator explicitly attests final nonexecution; a timeout or pending status
                // is not acceptable evidence. No native order mutation.
                await SaveAndCheckAsync(refund, ct);
            }

            await tx.CommitAsync(ct);
            return true;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private async Task ObserveAsync(PaymentRefund claimed, BehpardakhtRefundSubmission result, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var row = await db.Set<PaymentRefund>().AsTracking().SingleOrDefaultAsync(x =>
                x.Id == claimed.Id && x.Revision == claimed.Revision && x.Status == PaymentRefundStatus.Submitting, ct);
            if (row == null)
            {
                return;
            }

            string tracking = result?.TrackingReference;
            if (tracking != null && await db.Set<PaymentRefund>().AsNoTracking().AnyAsync(
                x => x.Id != row.Id && x.TrackingReference == tracking, ct))
            {
                tracking = null;
            }

            row.ObserveSubmission(result?.BankStatus, tracking, DateTime.UtcNow);
            await SaveAndCheckAsync(row, ct);
            await tx.CommitAsync(ct);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private Task<PaymentAttempt> ReadAttemptAsync(int storeId, Guid paymentId, CancellationToken ct)
        => db.Set<PaymentAttempt>().AsNoTracking().SingleOrDefaultAsync(x => storeId > 0 &&
            paymentId != Guid.Empty && x.StoreId == storeId && x.PublicId == paymentId &&
            x.ProviderSystemName == BehpardakhtProvider.SystemName, ct);

    private Task<Order> ReadOrderAsync(PaymentAttempt attempt, bool tracking, CancellationToken ct)
        => (tracking ? db.Set<Order>().AsTracking() : db.Set<Order>().AsNoTracking())
            .SingleOrDefaultAsync(x => x.Id == attempt.OrderId && x.StoreId == attempt.StoreId && !x.Deleted, ct);

    private Task<PaymentRefund> ReadRefundAsync(PaymentAttempt attempt, Guid refundId, Guid revision, CancellationToken ct)
        => attempt == null || refundId == Guid.Empty || revision == Guid.Empty
            ? Task.FromResult<PaymentRefund>(null)
            : db.Set<PaymentRefund>().AsTracking().SingleOrDefaultAsync(x =>
                x.PaymentAttemptId == attempt.Id && x.PublicId == refundId && x.Revision == revision, ct);

    private Task<long> AppliedAmountAsync(int attemptId, CancellationToken ct)
        => db.Set<PaymentRefund>().AsNoTracking().Where(x => x.PaymentAttemptId == attemptId &&
            x.Status == PaymentRefundStatus.Applied).SumAsync(x => x.Amount, ct);

    private async Task<BehpardakhtCredentials> ReadCredentialsAsync(PaymentAttempt attempt, CancellationToken ct)
        => BehpardakhtCredentialProtection.Parse(await configurations.CredentialStore.ResolveAsync(attempt, ct));

    private async Task SaveAndCheckAsync(PaymentRefund refund, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        if (refund.Id <= 0 || !await db.Set<PaymentRefund>().AsNoTracking().AnyAsync(x =>
            x.Id == refund.Id && x.Revision == refund.Revision && x.Status == refund.Status &&
            x.HoldsReservation == refund.HoldsReservation, ct))
        {
            throw new InvalidOperationException("Refund intent was not persisted in the transaction.");
        }
    }

    private bool IsIndependentScope()
        => db.Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer" &&
            db.Database.CurrentTransaction == null && System.Transactions.Transaction.Current == null &&
            !db.ChangeTracker.HasChanges() && !db.ChangeTracker.Entries<PaymentRefund>().Any() &&
            !db.ChangeTracker.Entries<PaymentAttempt>().Any() && !db.ChangeTracker.Entries<Order>().Any();

    private bool IsNativeScope(int storeId)
        => stores.CurrentStore?.Id == storeId && currencies.PrimaryCurrency?.CurrencyCode == "IRR";

    private static bool CanReview(PaymentRefund refund, int actorId, DateTime now)
        => actorId > 0 && refund.SubmittedBy.HasValue && refund.SubmittedBy != actorId && refund.HoldsReservation &&
            (refund.Status is PaymentRefundStatus.Pending or PaymentRefundStatus.Unknown ||
                (refund.Status == PaymentRefundStatus.Submitting && refund.UpdatedOnUtc <= now - StaleSubmissionAge));
}
