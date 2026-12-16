using System;
using System.Data;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Moq;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Checkout.Shipping;
using BonakMarket.Core.Checkout.ShoppingLists;
using BonakMarket.Core.Common;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Messaging;
using BonakMarket.Core.Security;
using BonakMarket.Core.Stores;
using BonakMarket.Data;
using BonakMarket.Data.Hooks;
using BonakMarket.Data.Providers;
using BonakMarket.Engine;
using BonakMarket.Messaging.Configuration;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;
using BonakMarket.Messaging.Services;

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
        Assert.That(rows.Select(x => x.Kind), Is.EquivalentTo(Enum.GetValues<CustomerNotificationKind>()
            .Where(x => (int)x >= (int)CustomerNotificationKind.OrderPlaced && (int)x <= (int)CustomerNotificationKind.OrderCancelled)));

        var other = NewOrder(_otherId, _storeId);
        var otherStore = NewOrder(_ownerId, _otherStoreId);
        db.Orders.Add(other);
        await StageAndSaveAsync(db, other);
        db.Orders.Add(otherStore);
        await StageAndSaveAsync(db, otherStore);

        var owner = await db.Customers.SingleAsync(x => x.Id == _ownerId, Ct);
        var otherCustomer = await db.Customers.SingleAsync(x => x.Id == _otherId, Ct);
        var service = new CustomerNotificationService(db, Mock.Of<IPermissionService>());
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

    [Test]
    public async Task Disabled_policy_suppresses_new_milestones_without_removing_existing_history()
    {
        await using var db = CreateContext();
        var order = NewOrder(_ownerId, _storeId);
        db.Orders.Add(order);
        await StageAndSaveAsync(db, order);

        order.PaymentStatus = PaymentStatus.Paid;
        order.PaidDateUtc = DateTime.UtcNow;
        await StageAndSaveAsync(db, order, store: new CustomerNotificationSettings { PaymentConfirmed = false });

        order.ShippingStatus = ShippingStatus.Shipped;
        await StageAndSaveAsync(db, order, new CustomerNotificationSettings { Enabled = false });

        order.ShippingStatus = ShippingStatus.Delivered;
        await StageAndSaveAsync(db, order);

        var kinds = await db.CustomerNotifications.AsNoTracking().Where(x => x.OrderId == order.Id)
            .Select(x => x.Kind).ToListAsync(Ct);
        Assert.That(kinds, Is.EquivalentTo(new[]
        {
            CustomerNotificationKind.OrderPlaced, CustomerNotificationKind.OrderDelivered
        }));
    }

    [Test]
    public async Task Customer_preference_is_scoped_and_suppresses_only_future_milestones()
    {
        var owner = new Customer { Id = _ownerId };
        var other = new Customer { Id = _otherId };
        var settings = new Mock<ISettingFactory>(MockBehavior.Strict);
        settings.Setup(x => x.LoadSettingsAsync<CustomerNotificationSettings>(It.IsAny<int>()))
            .ReturnsAsync(new CustomerNotificationSettings());
        var preferences = new CustomerNotificationPreferenceService(
            new SimpleDbContextFactory<SmartDbContext>(CreateContext), settings.Object);
        await preferences.SetOrderStatusAsync(owner, _storeId, true, Ct);
        try
        {
            await using var db = CreateContext();
            var order = NewOrder(_ownerId, _storeId);
            db.Orders.Add(order);
            await StageAndSaveAsync(db, order);

            await preferences.SetOrderStatusAsync(owner, _storeId, false, Ct);
            await preferences.SetOrderStatusAsync(owner, _storeId, false, Ct);
            Assert.That((await preferences.GetOrderStatusAsync(owner, _storeId, Ct)).Enabled, Is.False);
            Assert.That((await preferences.GetOrderStatusAsync(owner, _otherStoreId, Ct)).Enabled, Is.True);
            Assert.That((await preferences.GetOrderStatusAsync(other, _storeId, Ct)).Enabled, Is.True);
            Assert.That(await CustomerNotificationPreferenceStorage.OrderStatus(db, _ownerId, _storeId).CountAsync(Ct),
                Is.EqualTo(1));

            order.PaymentStatus = PaymentStatus.Paid;
            order.PaidDateUtc = DateTime.UtcNow;
            await StageAndSaveAsync(db, order);

            await preferences.SetOrderStatusAsync(owner, _storeId, true, Ct);
            order.ShippingStatus = ShippingStatus.Shipped;
            await StageAndSaveAsync(db, order);

            var kinds = await db.CustomerNotifications.AsNoTracking().Where(x => x.OrderId == order.Id)
                .Select(x => x.Kind).ToListAsync(Ct);
            Assert.That(kinds, Is.EquivalentTo(new[]
            {
                CustomerNotificationKind.OrderPlaced, CustomerNotificationKind.OrderShipped
            }));
        }
        finally
        {
            await preferences.SetOrderStatusAsync(owner, _storeId, true, Ct);
        }
    }

    [Test]
    public async Task Customer_choice_is_preserved_when_admin_disables_delivery()
    {
        var owner = new Customer { Id = _ownerId };
        var settings = new Mock<ISettingFactory>(MockBehavior.Strict);
        settings.Setup(x => x.LoadSettingsAsync<CustomerNotificationSettings>(0))
            .ReturnsAsync(new CustomerNotificationSettings { Enabled = false });
        var preferences = new CustomerNotificationPreferenceService(
            new SimpleDbContextFactory<SmartDbContext>(CreateContext), settings.Object);
        var result = await preferences.SetOrderStatusAsync(owner, _storeId, true, Ct);
        Assert.That(result.Enabled, Is.True);
        Assert.That(result.AllowedByStorePolicy, Is.False);
    }

    [Test]
    public async Task Concurrent_first_opt_out_writes_do_not_create_duplicate_attributes()
    {
        var customer = new Customer { Id = _otherId };
        var settings = new Mock<ISettingFactory>(MockBehavior.Strict);
        settings.Setup(x => x.LoadSettingsAsync<CustomerNotificationSettings>(It.IsAny<int>()))
            .ReturnsAsync(new CustomerNotificationSettings());
        var preferences = new CustomerNotificationPreferenceService(
            new SimpleDbContextFactory<SmartDbContext>(CreateContext), settings.Object);

        await using var verify = CreateContext();
        Assert.That(await CustomerNotificationPreferenceStorage.OrderStatus(verify, _otherId, _otherStoreId).AnyAsync(Ct),
            Is.False);

        try
        {
            async Task<bool> AttemptAsync()
            {
                try
                {
                    return (await preferences.SetOrderStatusAsync(customer, _otherStoreId, false, Ct)) != null;
                }
                catch (CustomerNotificationPreferenceConflictException)
                {
                    return false;
                }
                catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 1205 })
                {
                    return false;
                }
                catch (SqlException ex) when (ex.Number == 1205)
                {
                    return false;
                }
            }

            var results = await Task.WhenAll(AttemptAsync(), AttemptAsync());
            Assert.That(results.Any(x => x), Is.True);
            Assert.That(await CustomerNotificationPreferenceStorage.OrderStatus(verify, _otherId, _otherStoreId)
                .CountAsync(Ct), Is.EqualTo(1));
            Assert.That((await preferences.GetOrderStatusAsync(customer, _otherStoreId, Ct)).Enabled, Is.False);
        }
        finally
        {
            await preferences.SetOrderStatusAsync(customer, _otherStoreId, true, Ct);
        }
    }

    [Test]
    public async Task Sms_is_independent_of_in_app_opt_out_and_coalesces_paid_placement()
    {
        var owner = new Customer { Id = _ownerId };
        var policy = new CustomerNotificationSettings
        {
            SmsEnabled = true, OrderPlacedSms = true, PaymentConfirmedSms = true
        };
        var settings = new Mock<ISettingFactory>(MockBehavior.Strict);
        settings.Setup(x => x.LoadSettingsAsync<CustomerNotificationSettings>(It.IsAny<int>())).ReturnsAsync(policy);
        var preferences = new CustomerNotificationPreferenceService(
            new SimpleDbContextFactory<SmartDbContext>(CreateContext), settings.Object);

        try
        {
            await preferences.SetOrderStatusAsync(owner, _storeId, false, Ct);
            await preferences.SetOrderSmsAsync(owner, _storeId, true, Ct);

            await using var db = CreateContext();
            var order = NewOrder(_ownerId, _storeId);
            order.PaymentStatus = PaymentStatus.Paid;
            order.PaidDateUtc = DateTime.UtcNow;
            db.Orders.Add(order);
            var stager = new Mock<IOrderSmsNotificationStager>(MockBehavior.Strict);
            stager.Setup(x => x.Stage(db, order, CustomerNotificationKind.OrderPlaced, true));
            await StageAndSaveAsync(db, order, policy, policy, stager.Object);
            stager.Verify(x => x.Stage(db, order, CustomerNotificationKind.OrderPlaced, true), Times.Once);
            Assert.That(await db.CustomerNotifications.AnyAsync(x => x.OrderId == order.Id, Ct), Is.False);
            Assert.That(await OrderSmsNotificationPolicy.GetDispatchOrderAsync(db, settings.Object,
                order.OrderGuid, _ownerId, _storeId, CustomerNotificationKind.OrderPlaced, Ct), Is.Not.Null);

            await preferences.SetOrderSmsAsync(owner, _storeId, false, Ct);
            Assert.That((await preferences.GetOrderStatusAsync(owner, _storeId, Ct)).Enabled, Is.False);
            Assert.That((await preferences.GetOrderSmsAsync(owner, _otherStoreId, Ct)).Enabled, Is.True);
            Assert.That(await OrderSmsNotificationPolicy.GetDispatchOrderAsync(db, settings.Object,
                order.OrderGuid, _ownerId, _storeId, CustomerNotificationKind.OrderPlaced, Ct), Is.Null);
            var next = NewOrder(_ownerId, _storeId);
            db.Orders.Add(next);
            await StageAndSaveAsync(db, next, policy, policy, stager.Object);
            stager.VerifyNoOtherCalls();
        }
        finally
        {
            await preferences.SetOrderStatusAsync(owner, _storeId, true, Ct);
            await preferences.SetOrderSmsAsync(owner, _storeId, true, Ct);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task OrderSmsTransportFencesBeforeProviderAndNeverReclaimsUncertainOutcome(bool ambiguous)
    {
        var policy = new CustomerNotificationSettings { SmsEnabled = true, OrderPlacedSms = true };
        var settings = new Mock<ISettingFactory>(MockBehavior.Strict);
        settings.Setup(x => x.LoadSettingsAsync<CustomerNotificationSettings>(It.IsAny<int>())).ReturnsAsync(policy);
        var preferences = new CustomerNotificationPreferenceService(
            new SimpleDbContextFactory<SmartDbContext>(CreateContext), settings.Object);
        await preferences.SetOrderSmsAsync(new Customer { Id = _ownerId }, _storeId, true, Ct);

        Guid orderGuid;
        Guid deliveryId;
        await using (var seed = CreateContext())
        {
            var order = NewOrder(_ownerId, _storeId);
            seed.Orders.Add(order);
            await StageAndSaveAsync(seed, order);
            orderGuid = order.OrderGuid;
            var intent = new OrderSmsIntent(orderGuid, _ownerId, _storeId,
                CustomerNotificationKind.OrderPlaced, false, DateTime.UtcNow);
            deliveryId = intent.DeliveryId();
            new OutboxPublisher(seed).Enqueue(intent.Envelope(true, deliveryId), MessageDestinations.OrderSms);
            await seed.SaveChangesAsync(Ct);
        }

        await using var db = CreateContext();
        var claim = await new MessageClaimStore(db).ClaimOutboxAsync(
            ProcessingOptions.From(new BonakMarket.Messaging.Configuration.MessagingSettings()), Ct);
        Assert.That(claim, Is.Not.Null);
        Assert.That(await db.Set<OutboxMessage>().Where(x => x.Id == claim.Id)
            .Select(x => x.MessageId).SingleAsync(Ct), Is.EqualTo(deliveryId));

        var profile = new Mock<IStorefrontSmsProfileService>(MockBehavior.Strict);
        profile.Setup(x => x.GetVerifiedPhoneAsync(_ownerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync("+989123456789");

        var sender = new Mock<ISmsSender>(MockBehavior.Strict);
        bool transactionFree = false;
        bool fenced = false;
        SmsSendRequest observed = null;
        sender.Setup(x => x.SendAsync(It.IsAny<SmsSendRequest>(), It.IsAny<CancellationToken>()))
            .Returns(async (SmsSendRequest request, CancellationToken ct) =>
            {
                observed = request;
                transactionFree = db.Database.CurrentTransaction == null &&
                    System.Transactions.Transaction.Current == null;
                await using var check = CreateContext();
                fenced = await check.Set<OutboxMessage>().AnyAsync(x => x.Id == claim.Id &&
                    x.Status == OutboxStatus.RequiresReview && x.LockId == claim.LockId, ct);
                if (ambiguous)
                {
                    throw new TimeoutException();
                }

                return new SmsSendResult("Mock", "accepted");
            });

        var transport = new OrderSmsTransport(db, settings.Object,
            new Lazy<IEnumerable<ISmsSender>>(() => new[] { sender.Object }),
            new Lazy<IEnumerable<IStorefrontSmsProfileService>>(() => new[] { profile.Object }),
            new SmsDispatchFence(db));

        Assert.That(await transport.DispatchAsync(claim.Id, claim.LockId, Ct), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(transactionFree, Is.True);
            Assert.That(fenced, Is.True);
            Assert.That(observed, Is.Not.Null);
            Assert.That(observed?.PhoneNumber, Is.EqualTo("+989123456789"));
            Assert.That(observed?.TemplateKey, Is.EqualTo("ORDERPLACED"));
            Assert.That(observed?.Kind, Is.EqualTo(SmsMessageKind.General));
        });
        Assert.That(await transport.DispatchAsync(claim.Id, claim.LockId, Ct), Is.False);
        sender.Verify(x => x.SendAsync(It.IsAny<SmsSendRequest>(), It.IsAny<CancellationToken>()), Times.Once);

        var row = await db.Set<OutboxMessage>().AsNoTracking().SingleAsync(x => x.Id == claim.Id, Ct);
        Assert.That(row.Status, Is.EqualTo(ambiguous ? OutboxStatus.RequiresReview : OutboxStatus.Published));
        Assert.That(await QueueQueries.DueOutbox(db, false).AnyAsync(x => x.Id == claim.Id, Ct), Is.False);
    }

    [Test]
    public async Task Available_stock_creates_one_private_notification_per_explicit_subscription()
    {
        var policy = new CustomerNotificationSettings { StockInApp = true, StockSms = true };
        var settings = new Mock<ISettingFactory>(MockBehavior.Strict);
        settings.Setup(x => x.LoadSettingsAsync<CustomerNotificationSettings>(It.IsAny<int>())).ReturnsAsync(policy);
        var processor = new StockNotificationBatchProcessor(
            new SimpleDbContextFactory<SmartDbContext>(CreateContext), settings.Object);
        await using var db = CreateContext();
        var product = NewStockProduct();
        db.Products.Add(product);
        await db.SaveChangesAsync(Ct);
        var a = new BackInStockSubscription { ProductId = product.Id, CustomerId = _ownerId,
            StoreId = _storeId, Channel = StockNotificationChannel.InApp, CreatedOnUtc = DateTime.UtcNow };
        var b = new BackInStockSubscription { ProductId = product.Id, CustomerId = _otherId,
            StoreId = _storeId, Channel = StockNotificationChannel.InApp, CreatedOnUtc = DateTime.UtcNow };
        var email = new BackInStockSubscription { ProductId = product.Id, CustomerId = _ownerId,
            StoreId = _otherStoreId, CreatedOnUtc = DateTime.UtcNow };
        db.BackInStockSubscriptions.AddRange(a, b, email);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var eligible = db.BackInStockSubscriptions.AsNoTracking().Where(x => x.Id == a.Id || x.Id == b.Id);
        var firstId = Math.Min(a.Id, b.Id);
        var secondId = Math.Max(a.Id, b.Id);
        Assert.That(await StockNotificationBatchProcessor.SelectBatchAsync(eligible, 0, 1, Ct), Is.EqualTo(new[] { firstId }));
        // Neither row has been processed: a failed first row cannot monopolize the next pass.
        Assert.That(await StockNotificationBatchProcessor.SelectBatchAsync(eligible, firstId, 1, Ct), Is.EqualTo(new[] { secondId }));
        Assert.That(await StockNotificationBatchProcessor.SelectBatchAsync(eligible, secondId, 1, Ct), Is.EqualTo(new[] { firstId }));
        Assert.That(await StockNotificationBatchProcessor.SelectBatchAsync(eligible, firstId, 2, Ct), Is.EqualTo(new[] { secondId, firstId }));

        Assert.That(await processor.ProcessAsync(db, a.Id, Ct), Is.True);
        db.ChangeTracker.Clear();
        Assert.That(await processor.ProcessAsync(db, a.Id, Ct), Is.False);
        Assert.That(await processor.ProcessAsync(db, b.Id, Ct), Is.True);
        db.ChangeTracker.Clear();
        Assert.That(await processor.ProcessAsync(db, email.Id, Ct), Is.False);
        Assert.That(await db.BackInStockSubscriptions.AnyAsync(x => x.Id == email.Id, Ct), Is.True);
        var records = await db.CustomerNotifications.AsNoTracking().Where(x => x.ProductId == product.Id).ToListAsync(Ct);
        Assert.That(records.Count, Is.EqualTo(2));
        Assert.That(records.All(x => x.OrderId == null && x.Kind == CustomerNotificationKind.BackInStock), Is.True);
        Assert.That(records.Select(x => x.StockSubscriptionId), Is.EquivalentTo(new int?[] { a.Id, b.Id }));
    }

    [Test]
    public async Task Saved_list_history_is_private_and_price_permission_applies_to_all_read_operations()
    {
        await using var db = CreateContext();
        var product = NewStockProduct();
        db.Products.Add(product);
        await db.SaveChangesAsync(Ct);

        var revision = Guid.NewGuid();
        var stock = new CustomerNotification
        {
            CustomerId = _ownerId, StoreId = _storeId, ProductId = product.Id,
            ShoppingListId = 101, ShoppingListItemId = 102, ShoppingListObservationRevision = revision,
            Kind = CustomerNotificationKind.ShoppingListBackInStock, CreatedOnUtc = DateTime.UtcNow
        };
        var price = new CustomerNotification
        {
            CustomerId = _ownerId, StoreId = _storeId, ProductId = product.Id,
            ShoppingListId = 101, ShoppingListItemId = 102, ShoppingListObservationRevision = revision,
            Kind = CustomerNotificationKind.ShoppingListPriceDrop, CreatedOnUtc = DateTime.UtcNow
        };
        db.CustomerNotifications.AddRange(stock, price);
        await db.SaveChangesAsync(Ct);

        var owner = await db.Customers.SingleAsync(x => x.Id == _ownerId, Ct);
        var other = await db.Customers.SingleAsync(x => x.Id == _otherId, Ct);
        var permissions = new Mock<IPermissionService>();
        permissions.Setup(x => x.Authorize(Permissions.Cart.AccessWishlist, It.IsAny<Customer>(), false)).Returns(true);
        permissions.Setup(x => x.AuthorizeAsync(Permissions.Cart.AccessWishlist, It.IsAny<Customer>(), false)).ReturnsAsync(true);
        var service = new CustomerNotificationService(db, permissions.Object);

        Assert.That(await service.Query(owner, _storeId).AnyAsync(x => x.Id == stock.Id, Ct), Is.True);
        Assert.That(await service.Query(owner, _storeId).AnyAsync(x => x.Id == price.Id, Ct), Is.False);
        Assert.That(await service.Query(other, _storeId).AnyAsync(x => x.Id == stock.Id, Ct), Is.False);
        Assert.That(await service.Query(owner, _otherStoreId).AnyAsync(x => x.Id == stock.Id, Ct), Is.False);
        Assert.That(await service.MarkReadAsync(owner, _storeId, price.Id, Ct), Is.False);

        int unread = await service.UnreadCountAsync(owner, _storeId, Ct);
        permissions.Setup(x => x.Authorize(Permissions.Catalog.DisplayPrice, It.IsAny<Customer>(), false)).Returns(true);
        permissions.Setup(x => x.AuthorizeAsync(Permissions.Catalog.DisplayPrice, It.IsAny<Customer>(), false)).ReturnsAsync(true);
        Assert.That(await service.UnreadCountAsync(owner, _storeId, Ct), Is.EqualTo(unread + 1));
        Assert.That(await service.Query(owner, _storeId).AnyAsync(x => x.Id == price.Id, Ct), Is.True);
        Assert.That(await service.MarkReadAsync(owner, _storeId, price.Id, Ct), Is.True);

        permissions.Setup(x => x.AuthorizeAsync(Permissions.Catalog.DisplayPrice, It.IsAny<Customer>(), false)).ReturnsAsync(false);
        await db.CustomerNotifications.Where(x => x.Id == price.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReadOnUtc, (DateTime?)null), Ct);
        await service.MarkAllReadAsync(owner, _storeId, Ct);
        Assert.That(await db.CustomerNotifications.AsNoTracking().Where(x => x.Id == price.Id)
            .Select(x => x.ReadOnUtc).SingleAsync(Ct), Is.Null);
        Assert.That(await db.CustomerNotifications.AsNoTracking().Where(x => x.Id == stock.Id)
            .Select(x => x.ReadOnUtc).SingleAsync(Ct), Is.Not.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Stock_sms_staging_is_idempotent_and_cancellation_prevents_send(bool cancel)
    {
        var policy = new CustomerNotificationSettings { StockSms = true };
        var settings = new Mock<ISettingFactory>(MockBehavior.Strict);
        settings.Setup(x => x.LoadSettingsAsync<CustomerNotificationSettings>(It.IsAny<int>())).ReturnsAsync(policy);
        var processor = new StockNotificationBatchProcessor(
            new SimpleDbContextFactory<SmartDbContext>(CreateContext), settings.Object);
        await using var db = CreateContext();
        var product = NewStockProduct();
        db.Products.Add(product);
        await db.SaveChangesAsync(Ct);
        var subscription = new BackInStockSubscription { ProductId = product.Id, CustomerId = _ownerId,
            StoreId = _storeId, Channel = StockNotificationChannel.Sms, CreatedOnUtc = DateTime.UtcNow };
        db.BackInStockSubscriptions.Add(subscription);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        Assert.That(await processor.ProcessAsync(db, subscription.Id, Ct), Is.True);
        db.ChangeTracker.Clear();
        Assert.That(await processor.ProcessAsync(db, subscription.Id, Ct), Is.False);
        var queued = await db.BackInStockSubscriptions.AsNoTracking().SingleAsync(x => x.Id == subscription.Id, Ct);
        var intent = new StockSmsIntent(subscription.Id, _ownerId, _storeId, product.Id,
            DateTime.SpecifyKind(queued.QueuedOnUtc.Value, DateTimeKind.Utc));
        var claim = await new MessageClaimStore(db).ClaimOutboxAsync(
            ProcessingOptions.From(new BonakMarket.Messaging.Configuration.MessagingSettings()), Ct);
        Assert.That(claim, Is.Not.Null);
        Assert.That(await db.Set<OutboxMessage>().Where(x => x.Id == claim.Id)
            .Select(x => x.MessageId).SingleAsync(Ct), Is.EqualTo(intent.DeliveryId()));

        if (cancel)
        {
            await db.BackInStockSubscriptions.Where(x => x.Id == subscription.Id).ExecuteDeleteAsync(Ct);
        }

        var profile = new Mock<IStorefrontSmsProfileService>(MockBehavior.Strict);
        profile.Setup(x => x.GetVerifiedPhoneAsync(_ownerId, It.IsAny<CancellationToken>())).ReturnsAsync("+989123456789");
        var sender = new Mock<ISmsSender>(MockBehavior.Strict);
        bool fenced = false;
        sender.Setup(x => x.SendAsync(It.IsAny<SmsSendRequest>(), It.IsAny<CancellationToken>()))
            .Returns(async (SmsSendRequest request, CancellationToken ct) =>
            {
                await using var check = CreateContext();
                fenced = db.Database.CurrentTransaction == null &&
                    !await check.BackInStockSubscriptions.AnyAsync(x => x.Id == subscription.Id, ct) &&
                    await check.Set<OutboxMessage>().AnyAsync(x => x.Id == claim.Id &&
                        x.Status == OutboxStatus.RequiresReview, ct);
                return new SmsSendResult("Mock", "accepted");
            });
        var transport = new StockSmsTransport(db, settings.Object,
            new Lazy<IEnumerable<ISmsSender>>(() => new[] { sender.Object }),
            new Lazy<IEnumerable<IStorefrontSmsProfileService>>(() => new[] { profile.Object }),
            new SmsDispatchFence(db));
        Assert.That(await transport.DispatchAsync(claim.Id, claim.LockId, Ct), Is.True);
        Assert.That(await transport.DispatchAsync(claim.Id, claim.LockId, Ct), Is.False);
        sender.Verify(x => x.SendAsync(It.IsAny<SmsSendRequest>(), It.IsAny<CancellationToken>()),
            cancel ? Times.Never() : Times.Once());
        Assert.That(fenced, Is.EqualTo(!cancel));
        Assert.That(await db.Set<OutboxMessage>().Where(x => x.Id == claim.Id).Select(x => x.Status).SingleAsync(Ct),
            Is.EqualTo(cancel ? OutboxStatus.Cancelled : OutboxStatus.Published));
    }

    [Test]
    public async Task Saved_list_disposition_is_atomic_silent_on_first_observation_and_rejects_stale_replay()
    {
        var enabled = new ShoppingListNotificationPreferences(true, true, true);
        var policy = new CustomerNotificationSettings
        {
            ListStockInApp = true, ListPriceDropInApp = true, ListDiscountInApp = true
        };
        var settings = new Mock<ISettingFactory>(MockBehavior.Strict);
        settings.Setup(x => x.LoadSettingsAsync<CustomerNotificationSettings>(It.IsAny<int>())).ReturnsAsync(policy);
        var permissions = new Mock<IPermissionService>();
        permissions.Setup(x => x.AuthorizeAsync(It.IsAny<string>(), It.IsAny<Customer>(), false)).ReturnsAsync(true);
        var processor = new ShoppingListNotificationBatchProcessor(
            new SimpleDbContextFactory<SmartDbContext>(CreateContext), settings.Object, null, permissions.Object);

        int itemId;
        int otherItemId;
        await using (var seed = CreateContext())
        {
            var now = DateTime.UtcNow;
            var product = NewStockProduct();
            var name = Guid.NewGuid().ToString("N");
            var list = new ShoppingList
            {
                CustomerId = _ownerId, StoreId = _storeId, Name = name, NameKey = ShoppingListSelection.NameKey(name),
                NotifyBackInStock = true, NotifyPriceDrop = true, NotifyDiscount = true,
                CreatedOnUtc = now, UpdatedOnUtc = now
            };
            seed.Products.Add(product);
            seed.ShoppingLists.Add(list);
            await seed.SaveChangesAsync(Ct);
            var selection = ShoppingListSelection.Encode([]);
            var item = new ShoppingListItem
            {
                ShoppingListId = list.Id, ProductId = product.Id, Quantity = 1,
                VariantSelection = selection, SelectionKey = ShoppingListSelection.Fingerprint(selection),
                CreatedOnUtc = now, UpdatedOnUtc = now
            };
            seed.ShoppingListItems.Add(item);
            var otherProduct = NewStockProduct();
            seed.Products.Add(otherProduct);
            await seed.SaveChangesAsync(Ct);
            var otherItem = new ShoppingListItem
            {
                ShoppingListId = list.Id, ProductId = otherProduct.Id, Quantity = 1,
                VariantSelection = selection, SelectionKey = ShoppingListSelection.Fingerprint(selection),
                CreatedOnUtc = now, UpdatedOnUtc = now
            };
            seed.ShoppingListItems.Add(otherItem);
            await seed.SaveChangesAsync(Ct);
            itemId = item.Id;
            otherItemId = otherItem.Id;
        }

        await using var db = CreateContext();
        async Task<ShoppingListNotificationCandidate> Due() => await ShoppingListNotificationBatchProcessor.Due(
            db, DateTime.UtcNow.AddHours(1), [_storeId], [_storeId], [_storeId])
            .SingleAsync(x => x.Item.Id == itemId, Ct);

        var initial = await Due();
        Assert.That(initial.Revision, Is.Null);
        var eligible = ShoppingListNotificationBatchProcessor.Due(db, DateTime.UtcNow.AddHours(1),
            [_storeId], [_storeId], [_storeId]).Where(x => x.Item.Id == itemId || x.Item.Id == otherItemId);
        var first = (await ShoppingListNotificationBatchProcessor.SelectBatchAsync(eligible, null, 0, 1, Ct)).Single();
        var second = (await ShoppingListNotificationBatchProcessor.SelectBatchAsync(eligible, first.DueUtc, first.Item.Id, 1, Ct)).Single();
        Assert.That(second.Item.Id, Is.Not.EqualTo(first.Item.Id));
        var wrapped = await ShoppingListNotificationBatchProcessor.SelectBatchAsync(eligible, second.DueUtc, second.Item.Id, 2, Ct);
        Assert.That(wrapped.Select(x => x.Item.Id), Is.EqualTo(new[] { first.Item.Id, second.Item.Id }));
        Assert.That(await processor.PersistAsync(db, initial, enabled, string.Empty, new(false, null, null, null), Ct), Is.True);
        db.ChangeTracker.Clear();
        Assert.That(await db.CustomerNotifications.AnyAsync(x => x.ShoppingListItemId == itemId, Ct), Is.False);
        Assert.That(await processor.PersistAsync(db, initial, enabled, string.Empty, new(true, 100m, false, "basis"), Ct), Is.False);
        db.ChangeTracker.Clear();

        var stock = await Due();
        Assert.That(await processor.PersistAsync(db, stock, enabled, string.Empty, new(true, 100m, false, "basis"), Ct), Is.True);
        db.ChangeTracker.Clear();
        var discount = await Due();
        Assert.That(await processor.PersistAsync(db, discount, enabled, string.Empty, new(true, 80m, true, "basis"), Ct), Is.True);
        db.ChangeTracker.Clear();
        Assert.That(await processor.PersistAsync(db, discount, enabled, string.Empty, new(true, 80m, true, "basis"), Ct), Is.False);
        db.ChangeTracker.Clear();

        var rows = await db.CustomerNotifications.AsNoTracking().Where(x => x.ShoppingListItemId == itemId).ToListAsync(Ct);
        Assert.That(rows.Select(x => x.Kind), Is.EquivalentTo(new[]
        {
            CustomerNotificationKind.ShoppingListBackInStock, CustomerNotificationKind.ShoppingListDiscount
        }));
        Assert.That(rows.All(x => x.CustomerId == _ownerId && x.StoreId == _storeId && x.OrderId == null &&
            x.StockSubscriptionId == null && x.ShoppingListObservationRevision.HasValue), Is.True);
        var state = await db.ShoppingListObservations.AsNoTracking().SingleAsync(x => x.ShoppingListItemId == itemId, Ct);
        Assert.That(state.UnitPrice, Is.EqualTo(80m));
        Assert.That(rows.Single(x => x.Kind == CustomerNotificationKind.ShoppingListDiscount).ShoppingListObservationRevision,
            Is.EqualTo(state.Revision));

        var stale = await Due();
        await db.ShoppingLists.Where(x => x.Id == stale.List.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.NotifyPriceDrop, false)
                .SetProperty(x => x.UpdatedOnUtc, DateTime.UtcNow.AddSeconds(1)), Ct);
        Assert.That(await processor.PersistAsync(db, stale, enabled, string.Empty, new(true, 20m, true, "basis"), Ct), Is.False);
        Assert.That(await db.CustomerNotifications.CountAsync(x => x.ShoppingListItemId == itemId, Ct), Is.EqualTo(2));
    }

    [Test]
    public async Task Saved_list_disabled_policy_does_not_open_database_context()
    {
        var factory = new Mock<IDbContextFactory<SmartDbContext>>(MockBehavior.Strict);
        var settings = new Mock<ISettingFactory>(MockBehavior.Strict);
        settings.Setup(x => x.LoadSettingsAsync<CustomerNotificationSettings>(0)).ReturnsAsync(new CustomerNotificationSettings());
        var processor = new ShoppingListNotificationBatchProcessor(factory.Object, settings.Object, null, Mock.Of<IPermissionService>());
        Assert.That(await processor.RunAsync(Ct), Is.Zero);
        factory.VerifyNoOtherCalls();
    }

    [Test]
    public async Task Saved_list_limits_use_durable_history_and_keep_direct_stock_independent()
    {
        await using var db = CreateContext();
        var now = DateTime.UtcNow;
        var product = NewStockProduct();
        db.Products.Add(product);
        await db.SaveChangesAsync(Ct);

        // These history subjects are immutable snapshots, not foreign keys.
        var direct = new CustomerNotification
        {
            CustomerId = _otherId, StoreId = _otherStoreId, ProductId = product.Id,
            Kind = CustomerNotificationKind.BackInStock, CreatedOnUtc = now
        };
        var firstList = new CustomerNotification
        {
            CustomerId = _otherId, StoreId = _otherStoreId, ProductId = product.Id,
            ShoppingListId = 1001, ShoppingListItemId = 1002, ShoppingListObservationRevision = Guid.NewGuid(),
            Kind = CustomerNotificationKind.ShoppingListPriceDrop, CreatedOnUtc = now
        };
        db.CustomerNotifications.AddRange(direct, firstList);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var options = new NotificationProcessingOptions(200, 50, 45, 100, 6);
        ShoppingListAlertKind[] proposed = [ShoppingListAlertKind.BackInStock, ShoppingListAlertKind.Discount];
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, Ct);
        var allowed = await ShoppingListNotificationThrottle.AllowAsync(db, _otherId, _otherStoreId,
            product.Id, now, proposed, options, Ct);
        Assert.That(allowed, Is.EqualTo(new[] { ShoppingListAlertKind.BackInStock }));
        Assert.That(await ShoppingListNotificationThrottle.AllowAsync(db, _ownerId, _otherStoreId,
            product.Id, now, proposed, options, Ct), Is.EqualTo(proposed));
        Assert.That(await ShoppingListNotificationThrottle.AllowAsync(db, _otherId, _storeId,
            product.Id, now, proposed, options, Ct), Is.EqualTo(proposed));
        Assert.That(await ShoppingListNotificationThrottle.AllowAsync(db, _otherId, _otherStoreId,
            product.Id, now.AddHours(7), proposed, options, Ct), Is.EqualTo(proposed));
        Assert.That(await ShoppingListNotificationThrottle.AllowAsync(db, _otherId, _otherStoreId,
            product.Id, now, proposed, options with { DailyLimit = 1 }, Ct), Is.Empty);
        await tx.CommitAsync(Ct);
    }

    [Test]
    public async Task Saved_list_cleanup_is_opt_in_and_preserves_unread_recent_and_direct_history()
    {
        await using var db = CreateContext();
        var product = NewStockProduct();
        db.Products.Add(product);
        await db.SaveChangesAsync(Ct);
        var now = DateTime.UtcNow;
        CustomerNotification Row(CustomerNotificationKind kind, DateTime created, DateTime? read) => new()
        {
            CustomerId = _ownerId, StoreId = _storeId, ProductId = product.Id,
            ShoppingListId = kind == CustomerNotificationKind.BackInStock ? null : 2001,
            ShoppingListItemId = kind == CustomerNotificationKind.BackInStock ? null : 2002,
            ShoppingListObservationRevision = kind == CustomerNotificationKind.BackInStock ? null : Guid.NewGuid(),
            Kind = kind, CreatedOnUtc = created, ReadOnUtc = read
        };
        var old = Row(CustomerNotificationKind.ShoppingListPriceDrop, now.AddDays(-200), now.AddDays(-190));
        var unread = Row(CustomerNotificationKind.ShoppingListDiscount, now.AddDays(-200), null);
        var recentlyRead = Row(CustomerNotificationKind.ShoppingListPriceDrop, now.AddDays(-200), now.AddDays(-1));
        var direct = Row(CustomerNotificationKind.BackInStock, now.AddDays(-200), now.AddDays(-190));
        db.CustomerNotifications.AddRange(old, unread, recentlyRead, direct);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var retention = new MessageRetentionService(db);
        var settings = new MessagingSettings { CleanupBatchSize = 500 };
        Assert.That(await retention.CleanupSavedListHistoryAsync(settings, Ct), Is.Zero);
        settings.ListNotificationCleanupEnabled = true;
        Assert.That(await retention.CleanupSavedListHistoryAsync(settings, Ct), Is.GreaterThanOrEqualTo(1));
        var remaining = await db.CustomerNotifications.AsNoTracking().Where(x => x.ProductId == product.Id)
            .Select(x => x.Id).ToArrayAsync(Ct);
        Assert.That(remaining, Is.EquivalentTo(new[] { unread.Id, recentlyRead.Id, direct.Id }));
    }

    private static Product NewStockProduct() => new()
    {
        Name = "Stock notification product", Published = true, Visibility = ProductVisibility.Full,
        ManageInventoryMethod = ManageInventoryMethod.ManageStock, BackorderMode = BackorderMode.NoBackorders,
        AllowBackInStockSubscriptions = true, StockQuantity = 5,
        CreatedOnUtc = DateTime.UtcNow, UpdatedOnUtc = DateTime.UtcNow
    };

    private static async Task StageAndSaveAsync(SmartDbContext db, Order order, CustomerNotificationSettings global = null,
        CustomerNotificationSettings store = null, IOrderSmsNotificationStager sms = null)
    {
        db.ChangeTracker.DetectChanges();
        // Test the production hook callback directly; registration is a separate application smoke test.
        var factory = new Mock<ISettingFactory>(MockBehavior.Strict);
        factory.Setup(x => x.LoadSettingsAsync<CustomerNotificationSettings>(0))
            .ReturnsAsync(global ?? new CustomerNotificationSettings());
        factory.Setup(x => x.LoadSettingsAsync<CustomerNotificationSettings>(order.StoreId))
            .ReturnsAsync(store ?? new CustomerNotificationSettings());
        await new OrderNotificationHook(factory.Object, sms).OnBeforeSaveCompletedAsync([new HookedEntity(db.Entry(order))], Ct);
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
        {
            factory.AddModelAssembly(typeof(SmartDbContext).Assembly);
            factory.AddModelAssembly(typeof(OutboxMessage).Assembly);
        });
        return new SmartDbContext((DbContextOptions<SmartDbContext>)builder.Options);
    }
}
