using System;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Data;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Applies independently verified money via the native order service and existing outbox.
/// Correlated callbacks may reach this boundary only for persisted verification; provisional confirmations cannot.</summary>
internal sealed class OnlinePaymentSettlementService(
    SmartDbContext db, IOrderProcessingService orders, ICurrencyService currencies, IOutboxPublisher outbox)
{
    internal async Task<OnlinePaymentSettlementOutcome> ApplyAsync(int trustedStoreId, Guid paymentId,
        string providerSystemName, CancellationToken cancellationToken)
    {
        if (trustedStoreId <= 0 || paymentId == Guid.Empty || !OnlinePaymentPolicy.IsSupported(providerSystemName))
        {
            throw new ArgumentException("A trusted store and payment identifier are required.");
        }

        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" ||
            db.Database.CurrentTransaction != null || System.Transactions.Transaction.Current != null ||
            db.ChangeTracker.HasChanges() ||
            db.ChangeTracker.Entries<PaymentAttempt>().Any() || db.ChangeTracker.Entries<Order>().Any())
        {
            throw new InvalidOperationException("Settlement requires an independent clean SQL Server unit of work.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var attempt = await db.Set<PaymentAttempt>().AsTracking().SingleOrDefaultAsync(
                x => x.StoreId == trustedStoreId && x.PublicId == paymentId &&
                    x.ProviderSystemName == providerSystemName, cancellationToken);
            if (attempt == null)
            {
                return OnlinePaymentSettlementOutcome.NotFound;
            }

            // Provisional bank observations are Unknown, not verified evidence.
            if (!OnlinePaymentSettlementPolicy.HasVerifiedEvidence(attempt))
            {
                return OnlinePaymentSettlementOutcome.NotVerified;
            }

            if (attempt.ApplicationStatus == PaymentApplicationStatus.Applied)
            {
                // Historical result, even if a later native refund changed the order status.
                return OnlinePaymentSettlementOutcome.AlreadyApplied;
            }

            if (attempt.ApplicationStatus == PaymentApplicationStatus.RequiresReview)
            {
                return OnlinePaymentSettlementOutcome.RequiresReview;
            }

            var order = await db.Set<Order>().AsTracking().SingleOrDefaultAsync(
                x => x.Id == attempt.OrderId && x.StoreId == trustedStoreId && !x.Deleted, cancellationToken);
            var currentCurrencyCode = currencies.PrimaryCurrency?.CurrencyCode;
            var duplicateSettlement = await db.Set<PaymentAttempt>().AsNoTracking().AnyAsync(
                x => x.OrderId == attempt.OrderId && x.Id != attempt.Id &&
                    (x.ApplicationStatus == PaymentApplicationStatus.Applied || x.HoldsOrderReservation),
                cancellationToken);

            // Include soft-deleted orders when detecting legacy native transaction references.
            var duplicateNativeReference = await db.Set<Order>().IgnoreQueryFilters().AsNoTracking().AnyAsync(
                x => x.Id != attempt.OrderId && x.PaymentMethodSystemName == providerSystemName &&
                    (x.CaptureTransactionId == attempt.ReferenceId ||
                        x.AuthorizationTransactionId == attempt.ReferenceId ||
                        x.AuthorizationTransactionId == attempt.Authority), cancellationToken);

            if (duplicateSettlement || duplicateNativeReference ||
                !OnlinePaymentSettlementPolicy.CanApply(attempt, order, currentCurrencyCode))
            {
                // An edited/cancelled/already-paid order or missing original identity must not
                // lose the verified bank payment. Keep it available for reconciliation.
                attempt.MarkRequiresReview(DateTime.UtcNow);
                await db.SaveChangesAsync(cancellationToken);
                if (!await db.Set<PaymentAttempt>().AsNoTracking().AnyAsync(x => x.Id == attempt.Id &&
                    x.Revision == attempt.Revision && x.ApplicationStatus == PaymentApplicationStatus.RequiresReview,
                    cancellationToken))
                {
                    throw new InvalidOperationException("Review status was not persisted in the settlement transaction.");
                }
                await transaction.CommitAsync(cancellationToken);
                return OnlinePaymentSettlementOutcome.RequiresReview;
            }

            return await ApplyVerifiedAsync(attempt, order, transaction, cancellationToken);
        }
        finally
        {
            // The caller must discard this unit of work after any exception or uncertain
            // commit. Prevent a later SaveChanges from accidentally replaying tracked writes.
            db.ChangeTracker.Clear();
        }
    }

    private async Task<OnlinePaymentSettlementOutcome> ApplyVerifiedAsync(PaymentAttempt attempt, Order order,
        IDbContextTransaction transaction, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Use existing native transaction fields. Do not assign PaymentStatus or publish
        // OrderPaidEvent ourselves. Native MarkOrderAsPaidAsync handles notes, status,
        // reward/gift-card effects, queued email and its existing event.
        order.AuthorizationTransactionId = attempt.Authority;
        order.CaptureTransactionId = attempt.ReferenceId;
        attempt.MarkApplied(DateTime.UtcNow);

        await orders.MarkOrderAsPaidAsync(order);
        if (order.PaymentStatus != PaymentStatus.Paid || !order.PaidDateUtc.HasValue ||
            order.CaptureTransactionId != attempt.ReferenceId ||
            order.AuthorizationTransactionId != attempt.Authority)
        {
            throw new InvalidOperationException("Native payment processing did not produce the expected result.");
        }

        // The publisher only stages in this same scoped SmartDbContext. This is a
        // distinct durable fact, NOT a second publication of native OrderPaidEvent.
        var message = PaymentAppliedOutbox.Create(attempt);
        outbox.Enqueue(message, MessageDestinations.Local);

        // Native SaveChanges calls use this same scope and outer transaction. No bank
        // network call is made here. All DB writes commit together or are rolled back.
        // Nontransactional native event consumers remain an activation blocker.
        await db.SaveChangesAsync(CancellationToken.None);
        // Confirm both rows were actually saved in this scope (e.g. a native
        // deferred SaveChanges must not produce a false successful outcome).
        var persistedAttempt = await db.Set<PaymentAttempt>().AsNoTracking().AnyAsync(
            x => x.Id == attempt.Id && x.Revision == attempt.Revision &&
                x.ApplicationStatus == PaymentApplicationStatus.Applied, CancellationToken.None);
        var persistedOrder = await db.Set<Order>().AsNoTracking().AnyAsync(
            x => x.Id == order.Id && x.PaymentStatusId == (int)PaymentStatus.Paid &&
                x.PaidDateUtc != null && x.CaptureTransactionId == attempt.ReferenceId &&
                x.AuthorizationTransactionId == attempt.Authority, CancellationToken.None);
        var persistedMessage = await db.Set<OutboxMessage>().AsNoTracking().AnyAsync(
            x => x.MessageId == message.MessageId && x.MessageType == message.MessageType &&
                x.MessageVersion == message.MessageVersion && x.StoreId == message.StoreId &&
                x.CorrelationId == message.CorrelationId && x.PartitionKey == message.PartitionKey &&
                x.Source == message.Source && x.Payload == message.Payload &&
                x.Destination == MessageDestinations.Local && x.Status == OutboxStatus.Pending,
            CancellationToken.None);
        if (!persistedAttempt || !persistedOrder || !persistedMessage)
        {
            throw new InvalidOperationException("The native order, payment attempt and durable event were not persisted together.");
        }

        await transaction.CommitAsync(CancellationToken.None);
        return OnlinePaymentSettlementOutcome.Applied;
    }
}
