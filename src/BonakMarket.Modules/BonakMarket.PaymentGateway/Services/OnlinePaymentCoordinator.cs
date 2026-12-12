using System;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Data;
using BonakMarket.Core.Stores;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Shared durable online payment workflow, invoked only by guarded HTTP integration.</summary>
internal sealed class OnlinePaymentCoordinator<TCredential, TCallback>(
    SmartDbContext db, IPaymentService payments, OnlinePaymentAdapter<TCredential, TCallback> adapter)
{
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Starts at most one bank request per persisted attempt. Requires an independent clean scope
    /// and a trusted native placement snapshot, never a request DTO.
    /// </summary>
    internal async Task<OnlinePaymentStartResult> StartAsync(OnlinePaymentSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        RequireIndependentUnitOfWork();
        if (!OnlinePaymentPolicy.IsValidSnapshot(snapshot) || snapshot.ProviderSystemName != adapter.SystemName)
        {
            throw new ArgumentException("A trusted whole-rial native order snapshot is required.", nameof(snapshot));
        }

        // Native activation remains authoritative. Cart-level eligibility must also be checked
        // during the future native checkout placement, before this post-placement entry point.
        if (!await payments.IsPaymentProviderEnabledAsync(adapter.SystemName, snapshot.StoreId))
        {
            return new(OnlinePaymentStartOutcome.ProviderDisabled);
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
        OnlinePaymentSaleObservation response = null;
        OnlinePaymentStartResult result = null;
        try
        {
            response = await adapter.Request(claim.Attempt, claim.Credential, claim.CallbackUrl, cancellationToken);
        }
        finally
        {
            // Even a disconnected caller must not release the reservation or trigger a second
            // sale. A crash or failed cleanup leaves the durable Initiating state unresolved.
            using var cleanup = new CancellationTokenSource(CleanupTimeout);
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
    internal async Task<OnlinePaymentCallbackOutcome> ConfirmCallbackAsync(int trustedStoreId, Guid paymentId,
        TCallback callback, CancellationToken cancellationToken)
    {
        RequireIndependentUnitOfWork();
        if (trustedStoreId <= 0 || paymentId == Guid.Empty)
        {
            return OnlinePaymentCallbackOutcome.InvalidCorrelation;
        }

        var claim = await ClaimConfirmationAsync(trustedStoreId, paymentId, callback, cancellationToken);
        if (claim.Outcome.HasValue)
        {
            return claim.Outcome.Value;
        }

        // No DB transaction spans Confirm. The provider sends the stored authority and any correlated candidate.
        // Do not reissue Confirm after a lost response: its idempotency is not contractually verified.
        OnlinePaymentConfirmationObservation observation = null;
        OnlinePaymentCallbackOutcome outcome = OnlinePaymentCallbackOutcome.RequiresReconciliation;
        try
        {
            observation = await adapter.Confirm(claim.Attempt, claim.Credential, callback, cancellationToken);
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(CleanupTimeout);
            outcome = await PersistConfirmationAsync(claim.Attempt, observation, cleanup.Token);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return outcome;
    }

    private async Task<(PaymentAttempt Attempt, TCredential Credential, OnlinePaymentCallbackOutcome? Outcome)> ClaimConfirmationAsync(
        int storeId, Guid paymentId, TCallback callback, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var attempt = await ReadCallbackAttemptAsync(storeId, paymentId, cancellationToken);
        if (attempt == null)
        {
            return (null, default, OnlinePaymentCallbackOutcome.InvalidCorrelation);
        }

        // A correlated unsuccessful browser return is not evidence that a charge cannot
        // occur. Render the neutral result without touching the reservation or PSP.
        if (adapter.IsUnsuccessfulBrowserReturn?.Invoke(attempt, callback) == true)
        {
            return (null, default, OnlinePaymentCallbackOutcome.UnsuccessfulBrowserReturn);
        }

        var correlation = adapter.Correlate(attempt, callback);
        if (!correlation.Matches || (attempt.ConfirmationStartedOnUtc.HasValue &&
            !string.Equals(attempt.ConfirmationCandidateReferenceId, correlation.CandidateReference, StringComparison.Ordinal)))
        {
            return (null, default, OnlinePaymentCallbackOutcome.InvalidCorrelation);
        }

        if (attempt.Status == PaymentAttemptStatus.Succeeded)
        {
            return (null, default, OnlinePaymentCallbackOutcome.AlreadyVerified);
        }

        if (attempt.ConfirmationStartedOnUtc.HasValue || attempt.Status == PaymentAttemptStatus.Verifying ||
            attempt.ConfirmationObservedOnUtc.HasValue)
        {
            return (null, default, attempt.ConfirmationMatchesRequest == true
                ? OnlinePaymentCallbackOutcome.ConfirmationObserved
                : OnlinePaymentCallbackOutcome.RequiresReconciliation);
        }

        if (!attempt.HoldsOrderReservation ||
            attempt.Status is not (PaymentAttemptStatus.AwaitingPayment or PaymentAttemptStatus.Unknown))
        {
            return (null, default, OnlinePaymentCallbackOutcome.NotReady);
        }

        // Confirm may be necessary even after a native order is cancelled/edited or the provider
        // is disabled. Observe the money movement; never settle the order here.
        // Credential resolver fails closed if the exact original account/version is missing.
        var credential = await adapter.ResolveCredential(attempt, cancellationToken);
        try
        {
            db.Attach(attempt);
            attempt.BeginVerification(DateTime.UtcNow, correlation.CandidateReference);
            await PersistAttemptAndCommitAsync(attempt, transaction, cancellationToken);
            return (attempt, credential, null);
        }
        finally
        {
            db.Entry(attempt).State = EntityState.Detached;
        }
    }

    private async Task<OnlinePaymentCallbackOutcome> PersistConfirmationAsync(PaymentAttempt claimed,
        OnlinePaymentConfirmationObservation observation, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var attempt = await ReadCallbackAttemptAsync(claimed.StoreId, claimed.PublicId, cancellationToken);
        if (attempt == null || attempt.Revision != claimed.Revision ||
            attempt.Status != PaymentAttemptStatus.Verifying || !attempt.HoldsOrderReservation ||
            attempt.ConfirmationObservedOnUtc.HasValue)
        {
            return OnlinePaymentCallbackOutcome.RequiresReconciliation;
        }

        try
        {
            db.Attach(attempt);
            var now = DateTime.UtcNow;
            attempt.RecordConfirmationObservation(observation?.BankStatus, observation?.ReferenceId,
                observation?.ReportedAmount, observation?.HasMatchingConfirmation, now);

            // Never promote a browser value or a mere matching wire observation. The adapter
            // must establish authenticated finality and the original whole-rial amount.
            bool verified = observation?.HasMatchingConfirmation == true &&
                observation.VerifiedGatewayAmount == attempt.GatewayAmount &&
                OnlinePaymentPolicy.HasExactRialGatewayAmount(attempt) &&
                !string.IsNullOrWhiteSpace(observation.ReferenceId) &&
                !await db.Set<PaymentAttempt>().AsNoTracking().AnyAsync(x =>
                    x.Id != attempt.Id && x.ProviderSystemName == attempt.ProviderSystemName &&
                    x.MerchantAccountId == attempt.MerchantAccountId &&
                    x.ReferenceId == observation.ReferenceId, cancellationToken);
            if (verified)
            {
                attempt.RecordVerifiedPayment(attempt.Authority, observation.ReferenceId,
                    observation.VerifiedGatewayAmount.Value, PaymentAmountUnit.Rial, now);
            }

            await PersistAttemptAndCommitAsync(attempt, transaction, cancellationToken);
            return verified ? OnlinePaymentCallbackOutcome.AlreadyVerified
                : observation?.HasMatchingConfirmation == true
                    ? OnlinePaymentCallbackOutcome.ConfirmationObserved
                    : OnlinePaymentCallbackOutcome.RequiresReconciliation;
        }
        finally
        {
            db.Entry(attempt).State = EntityState.Detached;
        }
    }

    /// <summary>Persists a verified repeat of the original Zarinpal request, never a browser or inquiry status.</summary>
    internal async Task<bool> PersistRecoveredZarinpalAsync(PaymentAttempt snapshot, ZarinpalVerificationResult result,
        CancellationToken ct)
    {
        RequireIndependentUnitOfWork();
        if (adapter.SystemName != ZarinpalProvider.SystemName || snapshot.ProviderSystemName != adapter.SystemName ||
            result?.Status != 101 || !result.HasMatchingReference)
        {
            return false;
        }

        return await PersistRecoveredEvidenceAsync(snapshot, result.Status, result.ReferenceId, ct);
    }

    /// <summary>Accepts only explicit authenticated Mellat settlement evidence.</summary>
    internal Task<bool> PersistRecoveredBehpardakhtAsync(PaymentAttempt snapshot, int? status, CancellationToken ct)
    {
        RequireIndependentUnitOfWork();
        if (adapter.SystemName != BehpardakhtProvider.SystemName || snapshot.ProviderSystemName != adapter.SystemName ||
            status != 45 || string.IsNullOrWhiteSpace(snapshot.ConfirmationCandidateReferenceId))
        {
            return Task.FromResult(false);
        }

        return PersistRecoveredEvidenceAsync(snapshot, status.Value, snapshot.ConfirmationCandidateReferenceId, ct);
    }

    /// <summary>Accepts a previously claimed confirmation only with correlated PNA inquiry evidence.</summary>
    internal Task<bool> PersistRecoveredPardakhtNovinAsync(PaymentAttempt snapshot, PardakhtNovinInquiryResult result,
        CancellationToken ct)
    {
        RequireIndependentUnitOfWork();
        if (adapter.SystemName != PardakhtNovinProvider.SystemName || snapshot.ProviderSystemName != adapter.SystemName ||
            result?.HasConfirmedEvidence != true || result.ReportedAmount != snapshot.GatewayAmount ||
            !PardakhtNovinClient.IsSafeToken(snapshot.Authority))
        {
            return Task.FromResult(false);
        }

        return PersistRecoveredEvidenceAsync(snapshot, result.BankStatus, result.ReferenceId, ct);
    }

    private async Task<bool> PersistRecoveredEvidenceAsync(PaymentAttempt snapshot, int? status, string referenceId,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var attempt = await ReadCallbackAttemptAsync(snapshot.StoreId, snapshot.PublicId, ct);
        if (attempt == null || attempt.Revision != snapshot.Revision ||
            attempt.Status is not (PaymentAttemptStatus.Unknown or PaymentAttemptStatus.Verifying) ||
            !attempt.HoldsOrderReservation || !attempt.ConfirmationStartedOnUtc.HasValue ||
            !OnlinePaymentPolicy.HasExactRialGatewayAmount(attempt) ||
            (attempt.ConfirmationReportedAmount.HasValue && attempt.ConfirmationReportedAmount != attempt.GatewayAmount) ||
            (attempt.ConfirmationReferenceId != null && attempt.ConfirmationReferenceId != referenceId) ||
            await db.Set<PaymentAttempt>().AsNoTracking().AnyAsync(x =>
                x.Id != attempt.Id && x.ProviderSystemName == attempt.ProviderSystemName &&
                x.MerchantAccountId == attempt.MerchantAccountId && x.ReferenceId == referenceId, ct))
        {
            return false;
        }

        try
        {
            db.Attach(attempt);
            var now = DateTime.UtcNow;
            if (attempt.Status == PaymentAttemptStatus.Verifying && !attempt.ConfirmationObservedOnUtc.HasValue)
            {
                attempt.RecordConfirmationObservation(status, referenceId, null, true, now);
            }
            attempt.RecordVerifiedPayment(attempt.Authority, referenceId, attempt.GatewayAmount,
                PaymentAmountUnit.Rial, now);
            await PersistAttemptAndCommitAsync(attempt, transaction, ct);
            return true;
        }
        finally
        {
            db.Entry(attempt).State = EntityState.Detached;
        }
    }

    private Task<PaymentAttempt> ReadCallbackAttemptAsync(int storeId, Guid paymentId, CancellationToken cancellationToken)
        => db.Set<PaymentAttempt>().AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == paymentId &&
            x.StoreId == storeId && x.ProviderSystemName == adapter.SystemName, cancellationToken);

    private async Task<(PaymentAttempt Attempt, OnlinePaymentStartResult Result)> ReserveAsync(
        OnlinePaymentSnapshot snapshot, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var order = await ReadOrderAsync(snapshot, cancellationToken);
        if (order == null)
        {
            return (null, new(OnlinePaymentStartOutcome.OrderNotPayable));
        }

        var attempts = db.Set<PaymentAttempt>();
        var existing = await attempts.AsNoTracking().SingleOrDefaultAsync(
            x => x.OrderId == order.Id && x.IdempotencyKey == snapshot.IdempotencyKey, cancellationToken);

        if (existing != null)
        {
            if (!OnlinePaymentPolicy.MatchesAttempt(existing, snapshot))
            {
                return (null, new(OnlinePaymentStartOutcome.IdempotencyConflict));
            }

            // Only Created can be claimed. Unknown, Initiating, AwaitingPayment, etc. must not
            // send another sale even after a timeout, local expiry, cancellation or restart.
            return existing.Status == PaymentAttemptStatus.Created
                ? (existing, null)
                : (null, Existing(existing));
        }

        if (!OnlinePaymentPolicy.IsPayable(order, snapshot))
        {
            return (null, new(OnlinePaymentStartOutcome.OrderNotPayable));
        }

        if (await attempts.AsNoTracking().AnyAsync(x => x.OrderId == order.Id &&
            (x.HoldsOrderReservation || x.ApplicationStatus == PaymentApplicationStatus.Applied ||
                x.Status == PaymentAttemptStatus.Succeeded), cancellationToken))
        {
            return (null, new(OnlinePaymentStartOutcome.ReservationConflict));
        }

        // Native settings rows are read in this same serializable transaction. Admin credential
        // updates use the same isolation and reject any payment history in this store.
        var config = await adapter.Credentials.ReadAsync(snapshot.StoreId, cancellationToken);
        if (!adapter.Credentials.IsConfigured(config, snapshot.StoreId) ||
            await adapter.Credentials.HasOtherStoreConfigurationAsync(snapshot.StoreId, cancellationToken))
        {
            return (null, new(OnlinePaymentStartOutcome.NotConfigured));
        }

        var attempt = new PaymentAttempt(order.Id, order.StoreId, adapter.SystemName,
            config.AccountId, config.ConfigurationId, snapshot.IdempotencyKey,
            order.OrderTotal, snapshot.BaseCurrencyCode, PaymentAmountUnit.Rial, DateTime.UtcNow);
        attempt.BindOrderIdentity(order.OrderGuid, order.CustomerId, DateTime.UtcNow);

        try
        {
            attempts.Add(attempt);
            await PersistAttemptAndCommitAsync(attempt, transaction, cancellationToken);
            return (attempt, null);
        }
        finally
        {
            db.Entry(attempt).State = EntityState.Detached;
        }
    }

    private async Task<(PaymentAttempt Attempt, TCredential Credential, Uri CallbackUrl, OnlinePaymentStartResult Result)> ClaimAsync(
        OnlinePaymentSnapshot snapshot, Guid paymentId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var attempt = await ReadAttemptAsync(snapshot, paymentId, cancellationToken);
        if (!OnlinePaymentPolicy.MatchesAttempt(attempt, snapshot))
        {
            return (null, default, null, new(OnlinePaymentStartOutcome.IdempotencyConflict));
        }

        if (attempt.Status != PaymentAttemptStatus.Created)
        {
            return (null, default, null, Existing(attempt));
        }

        var order = await ReadOrderAsync(snapshot, cancellationToken);
        if (!attempt.HoldsOrderReservation || !OnlinePaymentPolicy.IsPayable(order, snapshot))
        {
            return (null, default, null, new(OnlinePaymentStartOutcome.OrderNotPayable, attempt.PublicId, attempt.Status));
        }

        var store = await db.Set<Store>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == snapshot.StoreId, cancellationToken);
        if (store == null)
        {
            return (null, default, null, new(OnlinePaymentStartOutcome.NotConfigured, attempt.PublicId, attempt.Status));
        }

        // No callback URL, token or credential is accepted from a customer. Resolve the persisted
        // immutable merchant configuration and native store origin before claiming initiation.
        var callbackUrl = OnlinePaymentPolicy.BuildCallbackUrl(store.GetBaseUri(), attempt.PublicId, adapter.SystemName);
        var credential = await adapter.ResolveCredential(attempt, cancellationToken);

        try
        {
            db.Attach(attempt);
            attempt.BeginInitiation(DateTime.UtcNow);
            await PersistAttemptAndCommitAsync(attempt, transaction, cancellationToken);
            return (attempt, credential, callbackUrl, null);
        }
        finally
        {
            db.Entry(attempt).State = EntityState.Detached;
        }
    }

    private async Task<OnlinePaymentStartResult> PersistOutcomeAsync(OnlinePaymentSnapshot snapshot,
        PaymentAttempt claimed, OnlinePaymentSaleObservation response, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var attempt = await ReadAttemptAsync(snapshot, claimed.PublicId, cancellationToken);
        if (!OnlinePaymentPolicy.MatchesAttempt(attempt, snapshot) ||
            attempt.Revision != claimed.Revision || attempt.Status != PaymentAttemptStatus.Initiating ||
            !attempt.HoldsOrderReservation)
        {
            return new(OnlinePaymentStartOutcome.RequiresReconciliation, claimed.PublicId);
        }

        var order = await ReadOrderAsync(snapshot, cancellationToken);
        try
        {
            db.Attach(attempt);
            if (response?.HasToken == true)
            {
                // Token lifetime is not contractually confirmed. Never invent an expiry.
                attempt.RecordAuthority(response.Authority, null, DateTime.UtcNow);
            }

            if (response?.HasToken != true || !OnlinePaymentPolicy.IsPayable(order, snapshot))
            {
                // No documented definitive negative code is available. Preserve the token
                // if one was issued, but do not redirect for an edited or cancelled order.
                attempt.MarkUnknown(DateTime.UtcNow);
            }

            await PersistAttemptAndCommitAsync(attempt, transaction, cancellationToken);

            // Never disclose a redirect until the authority is durably persisted.
            return attempt.Status == PaymentAttemptStatus.AwaitingPayment
                ? new(OnlinePaymentStartOutcome.AwaitingPayment, attempt.PublicId, attempt.Status, response.Handoff)
                : new(OnlinePaymentStartOutcome.RequiresReconciliation, attempt.PublicId, attempt.Status);
        }
        finally
        {
            db.Entry(attempt).State = EntityState.Detached;
        }
    }

    // Native SaveChanges can be deferred by a surrounding unit of work. Never issue
    // a PSP call or disclose a token unless the claimed revision actually reached SQL.
    private async Task PersistAttemptAndCommitAsync(PaymentAttempt attempt, IDbContextTransaction transaction, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        if (!await db.Set<PaymentAttempt>().AsNoTracking().AnyAsync(x =>
            x.PublicId == attempt.PublicId && x.Revision == attempt.Revision && x.Status == attempt.Status &&
            x.HoldsOrderReservation == attempt.HoldsOrderReservation && x.Authority == attempt.Authority, ct))
        {
            throw new InvalidOperationException("Payment attempt was not persisted in the current transaction.");
        }

        await transaction.CommitAsync(ct);
    }

    private Task<Order> ReadOrderAsync(OnlinePaymentSnapshot snapshot, CancellationToken cancellationToken)
        => db.Set<Order>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == snapshot.OrderId &&
            x.OrderGuid == snapshot.OrderGuid && x.CustomerId == snapshot.CustomerId &&
            x.StoreId == snapshot.StoreId && !x.Deleted, cancellationToken);

    private Task<PaymentAttempt> ReadAttemptAsync(OnlinePaymentSnapshot snapshot, Guid paymentId,
        CancellationToken cancellationToken)
        => db.Set<PaymentAttempt>().AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == paymentId &&
            x.OrderId == snapshot.OrderId && x.StoreId == snapshot.StoreId &&
            x.IdempotencyKey == snapshot.IdempotencyKey, cancellationToken);

    private static OnlinePaymentStartResult Existing(PaymentAttempt attempt)
        => new(attempt.Status is PaymentAttemptStatus.Initiating or PaymentAttemptStatus.Unknown
                or PaymentAttemptStatus.Verifying
            ? OnlinePaymentStartOutcome.RequiresReconciliation
            : OnlinePaymentStartOutcome.ExistingAttempt, attempt.PublicId, attempt.Status);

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
