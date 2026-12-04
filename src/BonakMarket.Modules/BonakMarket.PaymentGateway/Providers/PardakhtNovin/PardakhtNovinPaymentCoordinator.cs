using System;
using System.Data;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Data;
using BonakMarket.Core.Stores;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>
/// Durable PNA initiation orchestration for a committed native order. Internal and deliberately
/// not registered for runtime use until the callback and settlement flow are ready.
/// </summary>
internal sealed class PardakhtNovinPaymentCoordinator(
    SmartDbContext db, IPaymentService payments, PardakhtNovinConfigurationService configurations,
    PardakhtNovinCredentialResolver credentials, PardakhtNovinClient client)
{
    /// <summary>
    /// Starts at most one bank request per persisted attempt. Requires an independent clean scope
    /// and a trusted native placement snapshot, never a request DTO.
    /// </summary>
    internal async Task<PardakhtNovinStartResult> StartAsync(PardakhtNovinOrderSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        RequireIndependentUnitOfWork();
        if (!PardakhtNovinAttemptPolicy.IsValidSnapshot(snapshot))
        {
            throw new ArgumentException("A trusted whole-rial native order snapshot is required.", nameof(snapshot));
        }

        // Native activation remains authoritative. Cart-level eligibility must also be checked
        // during the future native checkout placement, before this post-placement entry point.
        if (!await payments.IsPaymentProviderEnabledAsync(PardakhtNovinProvider.SystemName, snapshot.StoreId))
        {
            return new(PardakhtNovinStartOutcome.ProviderDisabled);
        }

        RequireIndependentUnitOfWork();
        var reservation = await ReserveAsync(snapshot, cancellationToken);
        if (reservation.Result != null)
        {
            return reservation.Result;
        }

        var claim = await ClaimAsync(snapshot, reservation.Attempt.PublicId, cancellationToken);
        if (claim.Result != null)
        {
            return claim.Result;
        }

        // The Initiating state is now committed. Never send a request if the commit failed
        // or its outcome was uncertain. There is no SQL transaction around network I/O.
        PardakhtNovinSaleResult response = null;
        PardakhtNovinStartResult result = null;
        try
        {
            response = await client.RequestAsync(claim.Attempt, claim.Pin, claim.CallbackUrl, cancellationToken);
        }
        finally
        {
            // Even a disconnected caller must not release the reservation or trigger a second
            // sale. A crash or failed cleanup leaves the durable Initiating state unresolved.
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            result = await PersistOutcomeAsync(snapshot, claim.Attempt, response, cleanup.Token);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>
    /// Correlates a provisional callback and claims one bank confirmation. The store ID must
    /// be resolved by a trusted server entry point, never from a callback field. No payment
    /// success is inferred from browser data. Not exposed as a public endpoint in this phase.
    /// </summary>
    internal async Task<PardakhtNovinCallbackOutcome> ConfirmCallbackAsync(int trustedStoreId, Guid paymentId,
        string callbackToken, CancellationToken cancellationToken)
    {
        RequireIndependentUnitOfWork();
        if (trustedStoreId <= 0 || paymentId == Guid.Empty || !PardakhtNovinClient.IsSafeToken(callbackToken))
        {
            return PardakhtNovinCallbackOutcome.InvalidCorrelation;
        }

        var claim = await ClaimConfirmationAsync(trustedStoreId, paymentId, callbackToken, cancellationToken);
        if (claim.Outcome.HasValue)
        {
            return claim.Outcome.Value;
        }

        // No DB transaction spans Confirm. The same stored authority is sent, not callback data.
        // Do not reissue Confirm after a lost response: its idempotency is not contractually verified.
        PardakhtNovinConfirmationResult observation = null;
        PardakhtNovinCallbackOutcome outcome = PardakhtNovinCallbackOutcome.RequiresReconciliation;
        try
        {
            observation = await client.ConfirmAsync(claim.Attempt, claim.Pin, cancellationToken);
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            outcome = await PersistConfirmationAsync(claim.Attempt, observation, cleanup.Token);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return outcome;
    }

    private async Task<(PaymentAttempt Attempt, string Pin, PardakhtNovinCallbackOutcome? Outcome)> ClaimConfirmationAsync(
        int storeId, Guid paymentId, string callbackToken, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var attempt = await ReadCallbackAttemptAsync(storeId, paymentId, cancellationToken);
        if (attempt == null || !PardakhtNovinClient.IsSafeToken(attempt.Authority) ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(attempt.Authority), Encoding.UTF8.GetBytes(callbackToken)))
        {
            return (null, null, PardakhtNovinCallbackOutcome.InvalidCorrelation);
        }

        if (attempt.Status == PaymentAttemptStatus.Succeeded)
        {
            return (null, null, PardakhtNovinCallbackOutcome.AlreadyVerified);
        }

        if (attempt.ConfirmationStartedOnUtc.HasValue || attempt.Status == PaymentAttemptStatus.Verifying ||
            attempt.ConfirmationObservedOnUtc.HasValue)
        {
            return (null, null, attempt.ConfirmationMatchesRequest == true
                ? PardakhtNovinCallbackOutcome.ConfirmationObserved
                : PardakhtNovinCallbackOutcome.RequiresReconciliation);
        }

        if (!attempt.HoldsOrderReservation ||
            attempt.Status is not (PaymentAttemptStatus.AwaitingPayment or PaymentAttemptStatus.Unknown))
        {
            return (null, null, PardakhtNovinCallbackOutcome.NotReady);
        }

        // Confirm may be necessary even after a native order is cancelled/edited or the provider
        // is disabled. Observe the money movement; never settle the order here.
        // Credential resolver fails closed if the exact original account/version is missing.
        var pin = await credentials.ResolveAsync(attempt, cancellationToken);
        try
        {
            db.Attach(attempt);
            attempt.BeginVerification(DateTime.UtcNow);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (attempt, pin, null);
        }
        finally
        {
            db.Entry(attempt).State = EntityState.Detached;
        }
    }

    private async Task<PardakhtNovinCallbackOutcome> PersistConfirmationAsync(PaymentAttempt claimed,
        PardakhtNovinConfirmationResult observation, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var attempt = await ReadCallbackAttemptAsync(claimed.StoreId, claimed.PublicId, cancellationToken);
        if (attempt == null || attempt.Revision != claimed.Revision ||
            attempt.Status != PaymentAttemptStatus.Verifying || !attempt.HoldsOrderReservation ||
            attempt.ConfirmationObservedOnUtc.HasValue)
        {
            return PardakhtNovinCallbackOutcome.RequiresReconciliation;
        }

        try
        {
            db.Attach(attempt);
            // Even a matching bank status/RRN is not enough until the amount-binding
            // and final settlement contract is confirmed. Store evidence, leave Unknown.
            attempt.RecordConfirmationObservation(observation?.BankStatus, observation?.ReferenceId,
                observation?.ReportedAmount, observation?.HasMatchingConfirmation, DateTime.UtcNow);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return observation?.HasMatchingConfirmation == true
                ? PardakhtNovinCallbackOutcome.ConfirmationObserved
                : PardakhtNovinCallbackOutcome.RequiresReconciliation;
        }
        finally
        {
            db.Entry(attempt).State = EntityState.Detached;
        }
    }

    private Task<PaymentAttempt> ReadCallbackAttemptAsync(int storeId, Guid paymentId, CancellationToken cancellationToken)
        => db.Set<PaymentAttempt>().AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == paymentId &&
            x.StoreId == storeId && x.ProviderSystemName == PardakhtNovinProvider.SystemName, cancellationToken);

    private async Task<(PaymentAttempt Attempt, PardakhtNovinStartResult Result)> ReserveAsync(
        PardakhtNovinOrderSnapshot snapshot, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var order = await ReadOrderAsync(snapshot, cancellationToken);
        if (order == null)
        {
            return (null, new(PardakhtNovinStartOutcome.OrderNotPayable));
        }

        var attempts = db.Set<PaymentAttempt>();
        var existing = await attempts.AsNoTracking().SingleOrDefaultAsync(
            x => x.OrderId == order.Id && x.IdempotencyKey == snapshot.IdempotencyKey, cancellationToken);

        if (existing != null)
        {
            if (!PardakhtNovinAttemptPolicy.MatchesAttempt(existing, snapshot))
            {
                return (null, new(PardakhtNovinStartOutcome.IdempotencyConflict));
            }

            // Only Created can be claimed. Unknown, Initiating, AwaitingPayment, etc. must not
            // send another sale even after a timeout, local expiry, cancellation or restart.
            return existing.Status == PaymentAttemptStatus.Created
                ? (existing, null)
                : (null, Existing(existing));
        }

        if (!PardakhtNovinAttemptPolicy.IsPayable(order, snapshot))
        {
            return (null, new(PardakhtNovinStartOutcome.OrderNotPayable));
        }

        if (await attempts.AsNoTracking().AnyAsync(x => x.OrderId == order.Id &&
            (x.HoldsOrderReservation || x.ApplicationStatus == PaymentApplicationStatus.Applied ||
                x.Status == PaymentAttemptStatus.Succeeded), cancellationToken))
        {
            return (null, new(PardakhtNovinStartOutcome.ReservationConflict));
        }

        // Native settings rows are read in this same serializable transaction. Admin credential
        // updates use the same isolation and reject any payment history in this store.
        var config = await configurations.ReadAsync(snapshot.StoreId, cancellationToken);
        if (!configurations.IsConfigured(config, snapshot.StoreId) ||
            await configurations.HasOtherStoreConfigurationAsync(snapshot.StoreId, cancellationToken))
        {
            return (null, new(PardakhtNovinStartOutcome.NotConfigured));
        }

        var attempt = new PaymentAttempt(order.Id, order.StoreId, PardakhtNovinProvider.SystemName,
            config.MerchantAccountId, config.MerchantConfigurationId, snapshot.IdempotencyKey,
            order.OrderTotal, snapshot.BaseCurrencyCode, PaymentAmountUnit.Rial, DateTime.UtcNow);
        attempt.BindOrderIdentity(order.OrderGuid, order.CustomerId, DateTime.UtcNow);

        try
        {
            attempts.Add(attempt);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (attempt, null);
        }
        finally
        {
            db.Entry(attempt).State = EntityState.Detached;
        }
    }

    private async Task<(PaymentAttempt Attempt, string Pin, Uri CallbackUrl, PardakhtNovinStartResult Result)> ClaimAsync(
        PardakhtNovinOrderSnapshot snapshot, Guid paymentId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var attempt = await ReadAttemptAsync(snapshot, paymentId, cancellationToken);
        if (!PardakhtNovinAttemptPolicy.MatchesAttempt(attempt, snapshot))
        {
            return (null, null, null, new(PardakhtNovinStartOutcome.IdempotencyConflict));
        }

        if (attempt.Status != PaymentAttemptStatus.Created)
        {
            return (null, null, null, Existing(attempt));
        }

        var order = await ReadOrderAsync(snapshot, cancellationToken);
        if (!attempt.HoldsOrderReservation || !PardakhtNovinAttemptPolicy.IsPayable(order, snapshot))
        {
            return (null, null, null, new(PardakhtNovinStartOutcome.OrderNotPayable, attempt.PublicId, attempt.Status));
        }

        var store = await db.Set<Store>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == snapshot.StoreId, cancellationToken);
        if (store == null)
        {
            return (null, null, null, new(PardakhtNovinStartOutcome.NotConfigured, attempt.PublicId, attempt.Status));
        }

        // No callback URL, token or PIN is accepted from a customer. Resolve the persisted
        // immutable merchant configuration and native store origin before claiming initiation.
        var callbackUrl = PardakhtNovinAttemptPolicy.BuildCallbackUrl(store.GetBaseUri(), attempt.PublicId);
        var pin = await credentials.ResolveAsync(attempt, cancellationToken);

        try
        {
            db.Attach(attempt);
            attempt.BeginInitiation(DateTime.UtcNow);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (attempt, pin, callbackUrl, null);
        }
        finally
        {
            db.Entry(attempt).State = EntityState.Detached;
        }
    }

    private async Task<PardakhtNovinStartResult> PersistOutcomeAsync(PardakhtNovinOrderSnapshot snapshot,
        PaymentAttempt claimed, PardakhtNovinSaleResult response, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var attempt = await ReadAttemptAsync(snapshot, claimed.PublicId, cancellationToken);
        if (!PardakhtNovinAttemptPolicy.MatchesAttempt(attempt, snapshot) ||
            attempt.Revision != claimed.Revision || attempt.Status != PaymentAttemptStatus.Initiating ||
            !attempt.HoldsOrderReservation)
        {
            return new(PardakhtNovinStartOutcome.RequiresReconciliation, claimed.PublicId);
        }

        var order = await ReadOrderAsync(snapshot, cancellationToken);
        try
        {
            db.Attach(attempt);
            if (response?.HasToken == true)
            {
                // PNA token lifetime has not been confirmed. Never invent an expiry.
                attempt.RecordAuthority(response.Token, null, DateTime.UtcNow);
            }

            if (response?.HasToken != true || !PardakhtNovinAttemptPolicy.IsPayable(order, snapshot))
            {
                // No documented definitive negative code is available. Preserve the token
                // if one was issued, but do not redirect for an edited or cancelled order.
                attempt.MarkUnknown(DateTime.UtcNow);
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            // Never disclose a redirect until the authority is durably persisted.
            return attempt.Status == PaymentAttemptStatus.AwaitingPayment
                ? new(PardakhtNovinStartOutcome.AwaitingPayment, attempt.PublicId, attempt.Status, response.RedirectUrl)
                : new(PardakhtNovinStartOutcome.RequiresReconciliation, attempt.PublicId, attempt.Status);
        }
        finally
        {
            db.Entry(attempt).State = EntityState.Detached;
        }
    }

    private Task<Order> ReadOrderAsync(PardakhtNovinOrderSnapshot snapshot, CancellationToken cancellationToken)
        => db.Set<Order>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == snapshot.OrderId &&
            x.OrderGuid == snapshot.OrderGuid && x.CustomerId == snapshot.CustomerId &&
            x.StoreId == snapshot.StoreId && !x.Deleted, cancellationToken);

    private Task<PaymentAttempt> ReadAttemptAsync(PardakhtNovinOrderSnapshot snapshot, Guid paymentId,
        CancellationToken cancellationToken)
        => db.Set<PaymentAttempt>().AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == paymentId &&
            x.OrderId == snapshot.OrderId && x.StoreId == snapshot.StoreId &&
            x.IdempotencyKey == snapshot.IdempotencyKey, cancellationToken);

    private static PardakhtNovinStartResult Existing(PaymentAttempt attempt)
        => new(attempt.Status is PaymentAttemptStatus.Initiating or PaymentAttemptStatus.Unknown
                or PaymentAttemptStatus.Verifying
            ? PardakhtNovinStartOutcome.RequiresReconciliation
            : PardakhtNovinStartOutcome.ExistingAttempt, attempt.PublicId, attempt.Status);

    private void RequireIndependentUnitOfWork()
    {
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" ||
            db.Database.CurrentTransaction != null || System.Transactions.Transaction.Current != null ||
            db.ChangeTracker.HasChanges() || db.ChangeTracker.Entries<PaymentAttempt>().Any())
        {
            throw new InvalidOperationException("Payment initiation requires an independent clean SQL Server unit of work.");
        }
    }
}
