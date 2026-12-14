using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Checkout.Shipping;
using BonakMarket.Core.Common;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Messaging;
using BonakMarket.Core.Stores;
using BonakMarket.Data;
using BonakMarket.Data.Hooks;
using BonakMarket.Data.Providers;
using BonakMarket.Engine;

namespace BonakMarket.Core.Tests.Platform.Messaging;

/// <summary>Opt-in relational checks for native hook staging and notification scope.</summary>
[TestFixture]
[Category("Notifications.SqlServer")]
[NonParallelizable]
public sealed class CustomerNotificationSqlServerTests : ServiceTestBase
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private DataSettings _previousSettings;
    private string _database;
    private string _masterConnection;
    private bool _ownsDatabase;
    private int _ownerId;
    private int _otherId;
    private int _storeId;
    private int _otherStoreId;

    [OneTimeSetUp]
    public async Task SetUpSqlAsync()
    {
        string connection = Environment.GetEnvironmentVariable("BONAK_NOTIFICATIONS_TEST_SQLSERVER");
        if (string.IsNullOrWhiteSpace(connection))
        {
            Assert.Ignore("Set BONAK_NOTIFICATIONS_TEST_SQLSERVER to an isolated local SQL Server connection string.");
        }

        var builder = new SqlConnectionStringBuilder(connection);
        string host = builder.DataSource.ToLowerInvariant();
        if (host.StartsWith("tcp:", StringComparison.Ordinal))
        {
            host = host[4..];
        }

        host = host.Split(',', '\\')[0];
        if (host is not ("localhost" or "127.0.0.1" or "." or "(local)" or "(localdb)"))
        {
            Assert.Fail("Notification integration tests accept local SQL Server only.");
        }

        _database = "BonakNotificationTest_" + Guid.NewGuid().ToString("N");
        builder.InitialCatalog = "master";
        builder.AttachDBFilename = string.Empty;
        builder.Pooling = false;
        builder.Enlist = false;
        builder.MultipleActiveResultSets = false;
        _masterConnection = builder.ConnectionString;
        builder.InitialCatalog = _database;
        _previousSettings = DataSettings.Instance;

        try
        {
            await using (var sql = new SqlConnection(_masterConnection))
            {
                await sql.OpenAsync(Ct);
                await using var command = sql.CreateCommand();
                command.CommandText = $"CREATE DATABASE [{_database}]";
                await command.ExecuteNonQueryAsync(Ct);
                _ownsDatabase = true;
            }

            DataSettings.Instance = new DataSettings
            {
                AppVersion = BonakMarketVersion.Version,
                ConnectionString = builder.ConnectionString,
                TenantName = "NotificationTest",
                DbFactory = DbFactory.Load("sqlserver", new DefaultTypeScanner())
            };

            await using var db = CreateContext();
            Assert.That(await db.Database.EnsureCreatedAsync(Ct), Is.True);
            var now = DateTime.UtcNow;
            var currency = new Currency { Name = "Rial", CurrencyCode = "IRR", Rate = 1m,
                Published = true, CreatedOnUtc = now, UpdatedOnUtc = now };
            db.Currencies.Add(currency);
            await db.SaveChangesAsync(Ct);

            var store = new Store { Name = "Store A", Url = "https://a.example.test/",
                DefaultCurrencyId = currency.Id, PrimaryExchangeRateCurrencyId = currency.Id };
            var otherStore = new Store { Name = "Store B", Url = "https://b.example.test/",
                DefaultCurrencyId = currency.Id, PrimaryExchangeRateCurrencyId = currency.Id };
            var role = new CustomerRole { Name = "Registered", SystemName = SystemCustomerRoleNames.Registered,
                Active = true, IsSystemRole = true };
            var owner = NewCustomer("owner@example.test", role, now);
            var other = NewCustomer("other@example.test", role, now);
            db.Stores.AddRange(store, otherStore);
            db.Customers.AddRange(owner, other);
            await db.SaveChangesAsync(Ct);
            _ownerId = owner.Id;
            _otherId = other.Id;
            _storeId = store.Id;
            _otherStoreId = otherStore.Id;
        }
        catch
        {
            await DropSqlAsync();
            throw;
        }
    }

    [OneTimeTearDown]
    public async Task DropSqlAsync()
    {
        try
        {
            if (_ownsDatabase)
            {
                if (!_database.StartsWith("BonakNotificationTest_", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("Refusing to delete a non-test database.");
                }

                await using var sql = new SqlConnection(_masterConnection);
                await sql.OpenAsync(Ct);
                await using var command = sql.CreateCommand();
                command.CommandText = $"ALTER DATABASE [{_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_database}]";
                await command.ExecuteNonQueryAsync(Ct);
                _ownsDatabase = false;
            }
        }
        finally
        {
            if (_previousSettings != null)
            {
                DataSettings.Instance = _previousSettings;
            }
        }
    }

    [Test]
    public async Task Staged_notification_is_rolled_back_with_the_order()
    {
        int orderId;
        await using (var db = CreateContext())
        await using (var tx = await db.Database.BeginTransactionAsync(Ct))
        {
            var order = NewOrder(_ownerId, _storeId);
            db.Orders.Add(order);
            await StageAndSaveAsync(db, order);
            orderId = order.Id;
            Assert.That(await db.CustomerNotifications.AnyAsync(x => x.OrderId == orderId, Ct), Is.True);
            await tx.RollbackAsync(Ct);
        }

        await using var verify = CreateContext();
        Assert.That(await verify.Orders.AnyAsync(x => x.Id == orderId, Ct), Is.False);
        Assert.That(await verify.CustomerNotifications.AnyAsync(x => x.OrderId == orderId, Ct), Is.False);
    }

    [Test]
    public async Task Milestones_and_first_read_are_idempotent_and_owner_scoped()
    {
        await using var db = CreateContext();
        var order = NewOrder(_ownerId, _storeId);
        db.Orders.Add(order);
        await StageAndSaveAsync(db, order);
        order.PaymentStatus = PaymentStatus.Paid;
        order.PaidDateUtc = DateTime.UtcNow;
        await StageAndSaveAsync(db, order);
        order.ShippingStatus = ShippingStatus.PartiallyShipped;
        await StageAndSaveAsync(db, order);
        order.ShippingStatus = ShippingStatus.Shipped;
        await StageAndSaveAsync(db, order);
        order.ShippingStatus = ShippingStatus.Delivered;
        await StageAndSaveAsync(db, order);
        order.OrderStatus = OrderStatus.Cancelled;
        await StageAndSaveAsync(db, order);
        order.OrderStatus = OrderStatus.Pending;
        await StageAndSaveAsync(db, order);
        order.OrderStatus = OrderStatus.Cancelled;
        await StageAndSaveAsync(db, order);

        var rows = await db.CustomerNotifications.AsNoTracking().Where(x => x.OrderId == order.Id).ToListAsync(Ct);
        Assert.That(rows.Select(x => x.Kind), Is.EquivalentTo(Enum.GetValues<CustomerNotificationKind>()));

        var other = NewOrder(_otherId, _storeId);
        var otherStore = NewOrder(_ownerId, _otherStoreId);
        db.Orders.Add(other);
        await StageAndSaveAsync(db, other);
        db.Orders.Add(otherStore);
        await StageAndSaveAsync(db, otherStore);

        var owner = await db.Customers.SingleAsync(x => x.Id == _ownerId, Ct);
        var otherCustomer = await db.Customers.SingleAsync(x => x.Id == _otherId, Ct);
        var service = new CustomerNotificationService(db);
        var notification = rows.First();
        Assert.That(await service.MarkReadAsync(otherCustomer, _storeId, notification.Id, Ct), Is.False);
        Assert.That(await service.MarkReadAsync(owner, _otherStoreId, notification.Id, Ct), Is.False);
        Assert.That(await service.MarkReadAsync(owner, _storeId, notification.Id, Ct), Is.True);
        var firstRead = await db.CustomerNotifications.AsNoTracking()
            .Where(x => x.Id == notification.Id).Select(x => x.ReadOnUtc).SingleAsync(Ct);
        Assert.That(firstRead.HasValue, Is.True);
        Assert.That(await service.MarkReadAsync(owner, _storeId, notification.Id, Ct), Is.True);
        Assert.That(await db.CustomerNotifications.AsNoTracking()
            .Where(x => x.Id == notification.Id).Select(x => x.ReadOnUtc).SingleAsync(Ct), Is.EqualTo(firstRead));

        await service.MarkAllReadAsync(owner, _storeId, Ct);
        Assert.That(await service.UnreadCountAsync(owner, _storeId, Ct), Is.Zero);
        Assert.That(await service.UnreadCountAsync(otherCustomer, _storeId, Ct), Is.GreaterThan(0));
        Assert.That(await service.UnreadCountAsync(owner, _otherStoreId, Ct), Is.GreaterThan(0));
        Assert.That(await service.Query(owner, _storeId, true).AnyAsync(x => x.OrderId == order.Id, Ct), Is.True);
        Assert.That(await service.Query(owner, _storeId).AnyAsync(x => x.OrderId == other.Id || x.OrderId == otherStore.Id, Ct), Is.False);

        order.Deleted = true;
        await StageAndSaveAsync(db, order);
        Assert.That(await service.Query(owner, _storeId).AnyAsync(x => x.OrderId == order.Id, Ct), Is.False);
    }

    [Test]
    public async Task Order_lifecycle_lock_serializes_sessions_and_rejects_stale_operator_state()
    {
        int orderId;
        await using (var seed = CreateContext())
        {
            var order = NewOrder(_ownerId, _storeId);
            seed.Orders.Add(order);
            await StageAndSaveAsync(seed, order);
            orderId = order.Id;
        }

        await using var native = CreateContext();
        await using var storefront = CreateContext();
        var stale = await native.Orders.SingleAsync(x => x.Id == orderId, Ct);

        var lease = await OrderLifecycleLock.AcquireAsync(storefront, orderId, Ct);
        try
        {
            await using var tx = await storefront.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, Ct);
            await using (await OrderLifecycleLock.AcquireAsync(storefront, orderId, Ct))
            {
                var current = await storefront.Orders.SingleAsync(x => x.Id == orderId, Ct);
                await OrderLifecycleLock.EnsureCurrentAsync(storefront, current, "stale");
                current.OrderStatus = OrderStatus.Cancelled;
                await StageAndSaveAsync(storefront, current);
            }

            // The competing native writer must not enter until the outer lease is released.
            var pending = OrderLifecycleLock.AcquireAsync(native, orderId, Ct);
            await Task.Delay(150, Ct);
            Assert.That(pending.IsCompleted, Is.False);
            await tx.CommitAsync(Ct);
            await lease.DisposeAsync();
            await using var competingLease = await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.ThrowsAsync<InvalidOperationException>(() =>
                OrderLifecycleLock.EnsureCurrentAsync(native, stale, "stale"));
        }
        finally
        {
            await lease.DisposeAsync();
        }
    }

    [Test]
    public async Task Transaction_owned_order_lock_remains_held_until_transaction_finishes()
    {
        await using var first = CreateContext();
        await using var second = CreateContext();
        int resourceId = 2147483000;
        await using var transaction = await first.Database.BeginTransactionAsync(Ct);
        await using (await OrderLifecycleLock.AcquireAsync(first, resourceId, Ct))
        {
        }

        var pending = OrderLifecycleLock.AcquireAsync(second, resourceId, Ct);
        await Task.Delay(150, Ct);
        Assert.That(pending.IsCompleted, Is.False);
        await transaction.RollbackAsync(Ct);
        await using var lease = await pending.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static async Task StageAndSaveAsync(SmartDbContext db, Order order)
    {
        db.ChangeTracker.DetectChanges();
        // Test the production hook callback directly; registration is a separate application smoke test.
        await new OrderNotificationHook().OnBeforeSaveCompletedAsync([new HookedEntity(db.Entry(order))], Ct);
        await db.SaveChangesAsync(Ct);
    }

    private static Order NewOrder(int customerId, int storeId) => new()
    {
        CustomerId = customerId,
        StoreId = storeId,
        OrderGuid = Guid.NewGuid(),
        OrderTotal = 1000m,
        OrderStatus = OrderStatus.Pending,
        PaymentStatus = PaymentStatus.Pending,
        ShippingStatus = ShippingStatus.NotYetShipped,
        CustomerCurrencyCode = "IRR",
        CurrencyRate = 1m,
        CreatedOnUtc = DateTime.UtcNow,
        UpdatedOnUtc = DateTime.UtcNow
    };

    private static Customer NewCustomer(string email, CustomerRole role, DateTime now)
    {
        var customer = new Customer
        {
            Username = email, Email = email, Active = true, CreatedOnUtc = now, LastActivityDateUtc = now
        };
        customer.CustomerRoleMappings.Add(new CustomerRoleMapping { CustomerRole = role });
        return customer;
    }

    private static SmartDbContext CreateContext()
    {
        var builder = new DbContextOptionsBuilder<SmartDbContext>().UseDbFactory(factory =>
            factory.AddModelAssembly(typeof(SmartDbContext).Assembly));
        return new SmartDbContext((DbContextOptions<SmartDbContext>)builder.Options);
    }
}
