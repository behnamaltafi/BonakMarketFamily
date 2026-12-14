using System.Data.Common;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using BonakMarket.Core.Checkout.Shipping;
using BonakMarket.Core.Data;
using BonakMarket.Data.Caching;

namespace BonakMarket.Core.Checkout.Orders;

/// <summary>Serializes native order lifecycle operations on SQL Server, including across replicas.</summary>
public static class OrderLifecycleLock
{
    private const string SqlServer = "Microsoft.EntityFrameworkCore.SqlServer";
    private const string ResourcePrefix = "bonakmarket:order-lifecycle:";
    private static readonly string[] StateProperties =
    [
        nameof(Order.OrderGuid), nameof(Order.CustomerId), nameof(Order.StoreId), nameof(Order.Deleted),
        nameof(Order.OrderStatusId), nameof(Order.PaymentStatusId), nameof(Order.ShippingStatusId),
        nameof(Order.PaymentMethodSystemName), nameof(Order.OrderTotal), nameof(Order.RefundedAmount),
        nameof(Order.PaidDateUtc), nameof(Order.AuthorizationTransactionId), nameof(Order.CaptureTransactionId),
        nameof(Order.AuthorizationTransactionCode), nameof(Order.SubscriptionTransactionId), nameof(Order.CreditBalance),
        nameof(Order.RewardPointsWereAdded), nameof(Order.CompletedOn), nameof(Order.PaymentReferenceHashCode),
        nameof(Order.HasNewPaymentNotification)
    ];

    /// <summary>Whether the current database supports the shared lifecycle lock.</summary>
    public static bool IsSupported(SmartDbContext db) => db.Database.ProviderName == SqlServer;

    /// <summary>Acquires the shared order lock before any eligibility read or mutation.</summary>
    public static async Task<IAsyncDisposable> AcquireAsync(SmartDbContext db, int orderId, CancellationToken ct = default,
        string message = null)
    {
        if (!IsSupported(db))
        {
            return new Lease(null, null);
        }

        if (orderId <= 0 || System.Transactions.Transaction.Current != null)
        {
            throw new InvalidOperationException(message ?? "Order lifecycle requires a persisted order and an explicit database scope.");
        }

        var resource = ResourcePrefix + orderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            // Join an existing explicit transaction when no outer session lease owns the resource.
            // Transaction ownership keeps the lock until the caller commits. A nested call inside
            // an outer session lease must use Session ownership to avoid locking itself.
            await using var command = CreateCommand(db, resource,
                """
                DECLARE @owner nvarchar(32) = 'Session';
                IF @@TRANCOUNT > 0 AND APPLOCK_MODE('public', @resource, 'Session') <> 'Exclusive'
                    SET @owner = 'Transaction';
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock @Resource=@resource, @LockMode='Exclusive',
                    @LockOwner=@owner, @LockTimeout=10000;
                SELECT CASE WHEN @result >= 0 THEN @owner ELSE NULL END;
                """);
            // Once submitted, wait for the bounded lock result so cancellation cannot
            // leave an unobserved acquired session lease on a pooled connection.
            ct.ThrowIfCancellationRequested();
            var owner = await command.ExecuteScalarAsync(CancellationToken.None) as string;
            if (owner == null)
            {
                throw new TimeoutException(message ?? "Order lifecycle lock unavailable.");
            }

            if (owner == "Transaction")
            {
                await db.Database.CloseConnectionAsync();
                return new Lease(null, null);
            }

            return new Lease(db, resource, message);
        }
        catch
        {
            await db.Database.CloseConnectionAsync();
            throw;
        }
    }

    /// <summary>Rejects stale tracked lifecycle state without overwriting intentional in-scope payment fields.</summary>
    public static async Task EnsureCurrentAsync(SmartDbContext db, Order order, string message)
    {
        if (!IsSupported(db))
        {
            return;
        }

        var entry = db.Entry(order);
        var persisted = await entry.GetDatabaseValuesAsync();
        if (persisted == null || order.Deleted || (bool)persisted[nameof(Order.Deleted)] ||
            StateProperties.Any(name => !Equals(entry.OriginalValues[name], persisted[name])))
        {
            throw new InvalidOperationException(message);
        }
    }

    // Native callers may have loaded order items before the lock was acquired.
    // Reject a stale collection instead of restoring stock using stale quantities.
    internal static async Task EnsureItemsCurrentAsync(SmartDbContext db, Order order, string message)
    {
        if (!IsSupported(db))
        {
            return;
        }

        var persisted = await db.OrderItems.AsNoTracking().AsNoCaching()
            .Where(x => x.OrderId == order.Id).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.ProductId, x.Quantity, x.RawAttributes, x.BundleData }).ToListAsync();
        var current = order.OrderItems.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.ProductId, x.Quantity, x.RawAttributes, x.BundleData });
        if (!persisted.SequenceEqual(current))
        {
            throw new InvalidOperationException(message);
        }
    }

    // The existing native shipping calculations use loaded navigation collections.
    // In particular, adding a shipment does not necessarily change an Order column.
    internal static async Task EnsureShipmentsCurrentAsync(SmartDbContext db, Order order, string message)
    {
        if (!IsSupported(db))
        {
            return;
        }

        var persisted = await db.Shipments.AsNoTracking().AsNoCaching().Where(x => x.OrderId == order.Id)
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.ShippedDateUtc, x.DeliveryDateUtc }).ToListAsync();
        var current = order.Shipments.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.ShippedDateUtc, x.DeliveryDateUtc });
        var persistedItems = await db.Set<ShipmentItem>().AsNoTracking().AsNoCaching().Where(x => x.Shipment.OrderId == order.Id)
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.ShipmentId, x.OrderItemId, x.Quantity }).ToListAsync();
        var currentItems = order.Shipments.SelectMany(x => x.ShipmentItems).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.ShipmentId, x.OrderItemId, x.Quantity });
        if (!persisted.SequenceEqual(current) || !persistedItems.SequenceEqual(currentItems))
        {
            throw new InvalidOperationException(message);
        }
    }

    /// <summary>Rejects a shipment that was independently changed or removed before this operation.</summary>
    public static async Task EnsureShipmentCurrentAsync(SmartDbContext db, Shipment shipment, string message)
    {
        if (!IsSupported(db))
        {
            return;
        }

        var entry = db.Entry(shipment);
        var persisted = await entry.GetDatabaseValuesAsync();
        if (persisted == null ||
            !Equals(entry.OriginalValues[nameof(Shipment.OrderId)], persisted[nameof(Shipment.OrderId)]) ||
            !Equals(entry.OriginalValues[nameof(Shipment.ShippedDateUtc)], persisted[nameof(Shipment.ShippedDateUtc)]) ||
            !Equals(entry.OriginalValues[nameof(Shipment.DeliveryDateUtc)], persisted[nameof(Shipment.DeliveryDateUtc)]))
        {
            throw new InvalidOperationException(message);
        }
    }

    private static DbCommand CreateCommand(SmartDbContext db, string resource, string sql)
    {
        var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@resource";
        parameter.Value = resource;
        command.Parameters.Add(parameter);
        return command;
    }

    private sealed class Lease(SmartDbContext db, string resource, string message = null) : IAsyncDisposable
    {
        private bool _disposed;

        public async ValueTask DisposeAsync()
        {
            if (_disposed || db == null)
            {
                return;
            }

            _disposed = true;
            try
            {
                await using var command = CreateCommand(db, resource,
                    "DECLARE @result int; EXEC @result = sys.sp_releaseapplock @Resource=@resource, @LockOwner='Session'; SELECT @result;");
                if (Convert.ToInt32(await command.ExecuteScalarAsync(CancellationToken.None)) < 0)
                {
                    throw new InvalidOperationException(message ?? "Order lifecycle lock release failed.");
                }
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }
    }
}
