using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Checkout.Shipping.Scheduling;
using BonakMarket.Core.Data;
using BonakMarket.StorefrontApi.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Customer authorization and transactional transport around native cancellation.</summary>
public sealed class OrderCancellationService(SmartDbContext db, StorefrontRequestContext request,
    IOrderProcessingService processing, IPaymentService payments, CheckoutPlacementEvidenceStore placementEvidence,
    IDeliveryReservationService deliveryReservations, IConfiguration configuration)
{
    /// <summary>Gets or sets the native logger.</summary>
    public ILogger Logger { get; set; } = NullLogger.Instance;

    private bool IsSupported => OrderCancellationPolicy.IsEnabled(configuration) &&
        db.Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer";

    private bool HasCustomerScope => request.Customer != null && request.Customer.Id > 0 &&
        request.StoreId > 0 && !request.IsGuestCart;

    private IQueryable<Order> Owned() => StorefrontScope.Orders(db, request.Customer, request.StoreId);

    internal async Task<bool> CanCancelAsync(Order order, CancellationToken ct)
    {
        if (!IsSupported || !HasCustomerScope || !OrderCancellationPolicy.IsCandidate(order) ||
            order.CustomerId != request.Customer.Id || order.StoreId != request.StoreId)
        {
            return false;
        }

        // A current COD method name alone is not historical payment evidence.
        var evidence = await placementEvidence.ReadAsync(order.CustomerId, order.StoreId, order.OrderGuid, ct);
        if (!OrderCancellationPolicy.MatchesPlacement(order, evidence))
        {
            return false;
        }

        var provider = await payments.LoadPaymentProviderBySystemNameAsync(order.PaymentMethodSystemName, false, request.StoreId);
        if (provider == null || !OfflineCheckoutPolicy.IsSupported(provider.Metadata.SystemName,
                provider.Value.GetType().FullName, provider.Metadata.ModuleDescriptor?.SystemName) ||
            provider.Metadata.SystemName != OfflineCheckoutPolicy.CashOnDelivery)
        {
            return false;
        }

        if (await db.Shipments.AsNoTracking().AnyAsync(x => x.OrderId == order.Id, ct) ||
            await db.Set<RecurringPayment>().IgnoreQueryFilters().AsNoTracking().AnyAsync(x => x.InitialOrderId == order.Id, ct) ||
            await Owned().AsNoTracking().AnyAsync(x => x.Id == order.Id &&
                (x.GiftCardUsageHistory.Any() || x.WalletHistory.Any() || x.RedeemedRewardPointsEntry != null), ct) ||
            await db.GiftCards.AsNoTracking().AnyAsync(x => x.PurchasedWithOrderItem.OrderId == order.Id, ct))
        {
            return false;
        }

        // Fail closed on missing or unsupported products rather than partially restoring stock.
        var items = await db.Set<OrderItem>().IgnoreQueryFilters().AsNoTracking().Include(x => x.Product)
            .Where(x => x.OrderId == order.Id).ToListAsync(ct);
        return items.Count > 0 && items.All(x => x.Quantity > 0 && x.Product != null && !x.Product.Deleted &&
            x.Product.ProductType == ProductType.SimpleProduct && !x.Product.IsRecurring &&
            !x.Product.IsGiftCard && !x.Product.IsDownload && string.IsNullOrWhiteSpace(x.BundleData));
    }

    internal async Task<OrderCancellationResult> CancelAsync(int id, CancellationToken ct)
    {
        if (!HasCustomerScope)
        {
            return OrderCancellationResult.NotFound;
        }

        if (!IsSupported)
        {
            return OrderCancellationResult.Unavailable;
        }

        if (db.Database.CurrentTransaction != null || System.Transactions.Transaction.Current != null ||
            db.ChangeTracker.HasChanges() || db.ChangeTracker.Entries<Order>().Any() ||
            db.ChangeTracker.Entries<OrderItem>().Any() || db.ChangeTracker.Entries<Product>().Any())
        {
            throw new InvalidOperationException("Cancellation requires a clean order unit of work.");
        }

        // Do not acquire a lifecycle lock for an order outside the current customer/store scope.
        // Ownership is rechecked in the transaction after acquiring the native lock.
        if (!await Owned().AsNoTracking().AnyAsync(x => x.Id == id, ct))
        {
            return OrderCancellationResult.NotFound;
        }

        IAsyncDisposable lifecycle;
        try
        {
            lifecycle = await OrderLifecycleLock.AcquireAsync(db, id, ct);
        }
        catch (TimeoutException)
        {
            // No mutation has been attempted. Preserve the existing unavailable response.
            return OrderCancellationResult.Unavailable;
        }

        await using var lifecycleLease = lifecycle;
        bool releaseDelivery;
        // Hold the persisted order and eligibility reads through native SaveChanges calls.
        // Native operator lifecycle operations use the same lock. Do not retry on uncertain commit.
        await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            try
            {
                var order = await Owned().AsTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
                if (order == null)
                {
                    return OrderCancellationResult.NotFound;
                }

                if (order.OrderStatus == OrderStatus.Cancelled)
                {
                    return OrderCancellationResult.Cancelled;
                }

                if (!await CanCancelAsync(order, ct))
                {
                    return OrderCancellationResult.NotAllowed;
                }

                ct.ThrowIfCancellationRequested();
                await processing.CancelOrderAsync(order, notifyCustomer: true);
                await transaction.CommitAsync(CancellationToken.None);
                releaseDelivery = order.DeliverySlotId.HasValue;
            }
            catch
            {
                // Dispose rolls back an uncommitted transaction. Never flush the failed tracked changes.
                db.ChangeTracker.Clear();
                throw;
            }
        }

        // Native cancellation defers release when an outer transaction exists.
        // Use the same idempotent native release after commit, with its scheduled repair as fallback.
        if (releaseDelivery)
        {
            try
            {
                await deliveryReservations.TryReleaseForOrderAsync(id, CancellationToken.None);
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, $"Delivery release for cancelled order {id} deferred.");
            }
        }

        return OrderCancellationResult.Cancelled;
    }
}
