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
using BonakMarket.Core.Checkout.Shipping.Scheduling;
using BonakMarket.Core.Common;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Stores;
using BonakMarket.Data;
using BonakMarket.Data.Providers;
using BonakMarket.Engine;

namespace BonakMarket.Core.Tests.Shipping;

/// <summary>Opt-in local SQL Server verification of the actual native context and conditional updates.</summary>
[TestFixture]
[Category("Shipping.SqlServer")]
[NonParallelizable]
public sealed class DeliveryReservationSqlTests : ServiceTestBase
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private DataSettings _previousSettings;
    private string _database;
    private string _masterConnection;
    private bool _ownsDatabase;
    private int _storeId;
    private int _methodId;
    private int _scheduleId;
    private DeliveryReservationService _reservations;

    [OneTimeSetUp]
    public async Task SetUpSqlAsync()
    {
        var connection = Environment.GetEnvironmentVariable("BONAK_DELIVERY_TEST_SQLSERVER");
        if (string.IsNullOrWhiteSpace(connection))
            Assert.Ignore("Set BONAK_DELIVERY_TEST_SQLSERVER to an isolated local SQL Server connection string.");

        var builder = new SqlConnectionStringBuilder(connection);
        var host = builder.DataSource.ToLowerInvariant();
        if (host.StartsWith("tcp:", StringComparison.Ordinal))
            host = host[4..];
        host = host.Split(',', '\\')[0];

        if (host is not ("localhost" or "127.0.0.1" or "." or "(local)" or "(localdb)"))
            Assert.Fail("Delivery integration tests accept local SQL Server only.");

        _database = "BonakDeliveryTest_" + Guid.NewGuid().ToString("N");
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
                TenantName = "DeliveryTest",
                DbFactory = DbFactory.Load("sqlserver", new DefaultTypeScanner())
            };

            await using var db = CreateContext();
            Assert.That(await db.Database.EnsureCreatedAsync(Ct), Is.True);
            var now = DateTime.UtcNow;
            var currency = new Currency { Name = "Rial", CurrencyCode = "IRR", Rate = 1m,
                Published = true, CreatedOnUtc = now, UpdatedOnUtc = now };
            db.Currencies.Add(currency);
            await db.SaveChangesAsync(Ct);
            var store = new Store { Name = "Test store", Url = "https://delivery.example.test/",
                DefaultCurrencyId = currency.Id, PrimaryExchangeRateCurrencyId = currency.Id };
            var method = new ShippingMethod { Name = "Scheduled delivery" };
            db.Set<Store>().Add(store);
            db.ShippingMethods.Add(method);
            await db.SaveChangesAsync(Ct);
            var schedule = new DeliverySchedule { StoreId = store.Id, ShippingMethodId = method.Id,
                IsActive = true, IsSelectionRequired = true, TimeZoneId = "UTC", MinimumLeadTimeMinutes = 0 };
            db.DeliverySchedules.Add(schedule);
            await db.SaveChangesAsync(Ct);
            _storeId = store.Id;
            _methodId = method.Id;
            _scheduleId = schedule.Id;
            _reservations = new DeliveryReservationService(new ContextFactory());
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
                if (!_database.StartsWith("BonakDeliveryTest_", StringComparison.Ordinal))
                    throw new InvalidOperationException("Refusing to delete a non-test database.");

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
                DataSettings.Instance = _previousSettings;
        }
    }

    [Test]
    public async Task Concurrent_customers_cannot_allocate_the_last_slot_twice()
    {
        var slot = await SeedSlotAsync();
        var results = await Task.WhenAll(
            _reservations.TryHoldAsync(_storeId, 101, _methodId, Guid.NewGuid(), slot, Ct),
            _reservations.TryHoldAsync(_storeId, 102, _methodId, Guid.NewGuid(), slot, Ct));

        Assert.That(results.Count(x => x != null), Is.EqualTo(1));
        Assert.That(await AllocatedAsync(slot), Is.EqualTo(1));
    }

    [Test]
    public async Task Repeated_hold_and_release_are_idempotent_and_versioned()
    {
        int slot = await SeedSlotAsync();
        var guid = Guid.NewGuid();
        var first = await _reservations.TryHoldAsync(_storeId, 101, _methodId, guid, slot, Ct);
        var repeated = await _reservations.TryHoldAsync(_storeId, 101, _methodId, guid, slot, Ct);
        Assert.That(repeated.Id, Is.EqualTo(first.Id));
        Assert.That(repeated.ExpiresAtUtc, Is.EqualTo(first.ExpiresAtUtc));
        Assert.That(await AllocatedAsync(slot), Is.EqualTo(1));
        Assert.That(await _reservations.TryReleaseHoldAsync(_storeId, 999, first.Id, first.Version, Ct), Is.False);
        Assert.That(await _reservations.TryReleaseHoldAsync(_storeId, 101, first.Id, first.Version, Ct), Is.True);
        Assert.That(await _reservations.TryReleaseHoldAsync(_storeId, 101, first.Id, first.Version, Ct), Is.False);
        Assert.That(await AllocatedAsync(slot), Is.Zero);
        var next = await _reservations.TryHoldAsync(_storeId, 101, _methodId, guid, slot, Ct);
        Assert.That(next.Version, Is.GreaterThan(first.Version));
        Assert.That(await _reservations.TryReleaseHoldAsync(_storeId, 101, first.Id, first.Version, Ct), Is.False);
        Assert.That(await AllocatedAsync(slot), Is.EqualTo(1));
    }

    [Test]
    public async Task Failed_replacement_preserves_old_capacity_and_success_moves_one_allocation()
    {
        int oldSlot = await SeedSlotAsync();
        int newSlot = await SeedSlotAsync();
        var guid = Guid.NewGuid();
        var old = await _reservations.TryHoldAsync(_storeId, 101, _methodId, guid, oldSlot, Ct);
        var occupied = await _reservations.TryHoldAsync(_storeId, 102, _methodId, Guid.NewGuid(), newSlot, Ct);

        var failed = await _reservations.TryReplaceHoldAsync(_storeId, 101, _methodId, guid,
            old.Id, old.Version, newSlot, Ct);
        Assert.That(failed, Is.Null);
        Assert.That(await AllocatedAsync(oldSlot), Is.EqualTo(1));
        Assert.That(await AllocatedAsync(newSlot), Is.EqualTo(1));

        Assert.That(await _reservations.TryReleaseHoldAsync(_storeId, 102, occupied.Id, occupied.Version, Ct), Is.True);
        var moved = await _reservations.TryReplaceHoldAsync(_storeId, 101, _methodId, guid,
            old.Id, old.Version, newSlot, Ct);
        Assert.That(moved.Id, Is.EqualTo(old.Id));
        Assert.That(moved.ExpiresAtUtc, Is.LessThanOrEqualTo(old.ExpiresAtUtc));
        Assert.That(await AllocatedAsync(oldSlot), Is.Zero);
        Assert.That(await AllocatedAsync(newSlot), Is.EqualTo(1));
    }

    [Test]
    public async Task Cleanup_expires_only_overdue_provisional_allocations()
    {
        int expiredSlot = await SeedSlotAsync();
        int liveSlot = await SeedSlotAsync();
        var expired = await _reservations.TryHoldAsync(_storeId, 101, _methodId, Guid.NewGuid(), expiredSlot, Ct);
        var live = await _reservations.TryHoldAsync(_storeId, 102, _methodId, Guid.NewGuid(), liveSlot, Ct);

        await using var db = CreateContext();
        await db.DeliveryReservations.Where(x => x.Id == expired.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAtUtc, DateTime.UtcNow.AddMinutes(-1)), Ct);

        var task = new DeliveryReservationCleanupTask(db, _reservations);
        await task.Run(null, Ct);
        await task.Run(null, Ct);

        var status = await db.DeliveryReservations.AsNoTracking().Where(x => x.Id == expired.Id || x.Id == live.Id)
            .ToDictionaryAsync(x => x.Id, x => x.Status, Ct);
        Assert.That(status[expired.Id], Is.EqualTo(DeliveryReservationStatus.Expired));
        Assert.That(status[live.Id], Is.EqualTo(DeliveryReservationStatus.Held));
        Assert.That(await AllocatedAsync(expiredSlot), Is.Zero);
        Assert.That(await AllocatedAsync(liveSlot), Is.EqualTo(1));
    }

    [Test]
    public async Task Availability_reads_persisted_slots_without_mutating_the_calendar()
    {
        int availableId = await SeedSlotAsync();
        int disabledId = await SeedSlotAsync();
        await using (var db = CreateContext())
        {
            await db.DeliverySlots.Where(x => x.Id == disabledId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false), Ct);
        }

        var service = new DeliverySlotService(new ContextFactory());
        var first = await service.GetBookableAsync(_storeId, _methodId, Ct);
        var second = await service.GetBookableAsync(_storeId, _methodId, Ct);
        Assert.That(first.Select(x => x.Id), Does.Contain(availableId));
        Assert.That(first.Select(x => x.Id), Does.Not.Contain(disabledId));
        Assert.That(second.Select(x => x.Id), Is.EqualTo(first.Select(x => x.Id)));

        await using var verify = CreateContext();
        Assert.That(await verify.DeliverySlots.Where(x => x.Id == disabledId)
            .Select(x => x.IsActive).SingleAsync(Ct), Is.False);
    }

    [Test]
    public async Task Database_rejects_negative_or_excessive_allocation()
    {
        int slot = await SeedSlotAsync();
        await using var db = CreateContext();

        Assert.ThrowsAsync<SqlException>(async () =>
        {
            await db.DeliverySlots.Where(x => x.Id == slot)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.AllocatedCount, -1), Ct);
        });
        Assert.ThrowsAsync<SqlException>(async () =>
        {
            await db.DeliverySlots.Where(x => x.Id == slot)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.AllocatedCount, 2), Ct);
        });

        Assert.That(await AllocatedAsync(slot), Is.Zero);
    }

    [Test]
    public async Task Native_order_transaction_rollback_retains_hold_and_commit_confirms_it()
    {
        int slot = await SeedSlotAsync();
        var guid = Guid.NewGuid();
        int customerId;
        await using (var seed = CreateContext())
        {
            var suffix = guid.ToString("N");
            var customer = new Customer { Active = true, Username = "delivery-" + suffix,
                Email = suffix + "@example.test", CreatedOnUtc = DateTime.UtcNow, LastActivityDateUtc = DateTime.UtcNow };
            seed.Customers.Add(customer);
            await seed.SaveChangesAsync(Ct);
            customerId = customer.Id;
        }

        var hold = await _reservations.TryHoldAsync(_storeId, customerId, _methodId, guid, slot, Ct);
        var request = new ProcessPaymentRequest { StoreId = _storeId, CustomerId = customerId,
            OrderGuid = guid, DeliveryReservationId = hold.Id, DeliveryReservationVersion = hold.Version };

        await using (var db = CreateContext())
        await using (var tx = await db.Database.BeginTransactionAsync(Ct))
        {
            var claim = await DeliveryOrderReservation.ClaimAsync(db, new Order(), request, _methodId, true, Ct);
            Assert.That(claim.Error, Is.Null);
            await tx.RollbackAsync(Ct);
        }

        await using (var db = CreateContext())
        {
            Assert.That((await db.DeliveryReservations.AsNoTracking().SingleAsync(x => x.Id == hold.Id, Ct)).Status,
                Is.EqualTo(DeliveryReservationStatus.Held));
        }

        int orderId;
        await using (var db = CreateContext())
        await using (var tx = await db.Database.BeginTransactionAsync(Ct))
        {
            var order = new Order { CustomerId = customerId, StoreId = _storeId, OrderGuid = guid,
                OrderTotal = 1000m, OrderStatus = OrderStatus.Pending, PaymentStatus = PaymentStatus.Pending,
                ShippingStatus = ShippingStatus.NotYetShipped, CustomerCurrencyCode = "IRR", CurrencyRate = 1m,
                CreatedOnUtc = DateTime.UtcNow, UpdatedOnUtc = DateTime.UtcNow };
            var claim = await DeliveryOrderReservation.ClaimAsync(db, order, request, _methodId, true, Ct);
            Assert.That(claim.Error, Is.Null);
            db.Orders.Add(order);
            await db.SaveChangesAsync(Ct);
            await DeliveryOrderReservation.CompleteAsync(db, claim.Reservation, order, Ct);
            await tx.CommitAsync(Ct);
            orderId = order.Id;
        }

        int version;
        await using (var db = CreateContext())
        {
            var allocation = await db.DeliveryReservations.AsNoTracking().SingleAsync(x => x.Id == hold.Id, Ct);
            Assert.That(allocation.Status, Is.EqualTo(DeliveryReservationStatus.Confirmed));
            Assert.That(allocation.OrderId, Is.EqualTo(orderId));
            version = allocation.Version;
            var order = await db.Orders.SingleAsync(x => x.Id == orderId, Ct);
            Assert.That(order.DeliverySlotId, Is.EqualTo(slot));
            Assert.That(order.ScheduledDeliveryTimeZoneId, Is.EqualTo("UTC"));
            Assert.That(order.ScheduledDeliveryStartUtc, Is.Not.Null);
            Assert.That(order.PaymentStatus, Is.EqualTo(PaymentStatus.Pending));
            Assert.That(await _reservations.TryReleaseForOrderAsync(orderId, Ct), Is.False);
            Assert.That(await AllocatedAsync(slot), Is.EqualTo(1));
        }

        // A full target must not release the original allocation.
        int target = await SeedSlotAsync();
        var occupied = await _reservations.TryHoldAsync(_storeId, 102, _methodId, Guid.NewGuid(), target, Ct);
        Assert.That(await _reservations.TryRescheduleOrderAsync(_storeId, orderId, version, target, customerId, "Full", Ct), Is.False);
        Assert.That(await AllocatedAsync(slot), Is.EqualTo(1));
        Assert.That(await AllocatedAsync(target), Is.EqualTo(1));
        Assert.That(await _reservations.TryReleaseHoldAsync(_storeId, 102, occupied.Id, occupied.Version, Ct), Is.True);

        Assert.That(await _reservations.TryRescheduleOrderAsync(_storeId, orderId, version, target, customerId, "Customer requested", Ct), Is.True);
        Assert.That(await AllocatedAsync(slot), Is.Zero);
        Assert.That(await AllocatedAsync(target), Is.EqualTo(1));
        Assert.That(await _reservations.TryRescheduleOrderAsync(_storeId, orderId, version, slot, customerId, "Stale", Ct), Is.False);

        await using (var db = CreateContext())
        {
            var order = await db.Orders.SingleAsync(x => x.Id == orderId, Ct);
            var allocation = await db.DeliveryReservations.SingleAsync(x => x.Id == hold.Id, Ct);
            Assert.That(order.DeliverySlotId, Is.EqualTo(target));
            Assert.That(allocation.DeliverySlotId, Is.EqualTo(target));
            Assert.That(order.OrderTotal, Is.EqualTo(1000m));
            Assert.That(order.PaymentStatus, Is.EqualTo(PaymentStatus.Pending));
            Assert.That(order.ScheduledDeliveryStartUtc, Is.EqualTo(await db.DeliverySlots.Where(x => x.Id == target).Select(x => x.StartUtc).SingleAsync(Ct)));
            var note = await db.OrderNotes.SingleAsync(x => x.OrderId == orderId, Ct);
            Assert.That(note.DisplayToCustomer, Is.False);
            Assert.That(note.Note, Does.Contain("Customer requested"));
            version = allocation.Version;

            order.ShippingStatus = ShippingStatus.PartiallyShipped;
            await db.SaveChangesAsync(Ct);
            Assert.That(await _reservations.TryRescheduleOrderAsync(_storeId, orderId, version, slot, customerId, "Dispatched", Ct), Is.False);
            order.ShippingStatus = ShippingStatus.NotYetShipped;
            order.OrderStatus = OrderStatus.Cancelled;
            await db.SaveChangesAsync(Ct);
        }

        Assert.That(await _reservations.TryRescheduleOrderAsync(_storeId, orderId, version, slot, customerId, "Cancelled", Ct), Is.False);
        Assert.That(await _reservations.TryExpireHoldAsync(_storeId, customerId, hold.Id, version, Ct), Is.False);
        Assert.That(await AllocatedAsync(target), Is.EqualTo(1));
        Assert.That(await _reservations.TryReleaseForOrderAsync(orderId, Ct), Is.True);
        Assert.That(await _reservations.TryReleaseCancelledOrderAsync(hold.Id, version, Ct), Is.False);
        Assert.That(await AllocatedAsync(target), Is.Zero);
    }

    private async Task<int> SeedSlotAsync()
    {
        await using var db = CreateContext();
        // SQL Server datetime can round ticks; a unique second-based offset avoids collisions.
        int offset = await db.DeliverySlots.CountAsync(Ct);
        var start = DateTime.UtcNow.Date.AddDays(1).AddHours(8).AddSeconds(offset * 10);
        var slot = new DeliverySlot { DeliveryScheduleId = _scheduleId, StartUtc = start,
            EndUtc = start.AddHours(1), Capacity = 1, IsActive = true };
        db.DeliverySlots.Add(slot);
        await db.SaveChangesAsync(Ct);
        return slot.Id;
    }

    private static async Task<int> AllocatedAsync(int slotId)
    {
        await using var db = CreateContext();
        return await db.DeliverySlots.Where(x => x.Id == slotId).Select(x => x.AllocatedCount).SingleAsync(Ct);
    }

    private static SmartDbContext CreateContext()
    {
        var builder = new DbContextOptionsBuilder<SmartDbContext>().UseDbFactory(factory =>
            factory.AddModelAssembly(typeof(SmartDbContext).Assembly));
        return new SmartDbContext((DbContextOptions<SmartDbContext>)builder.Options);
    }

    private sealed class ContextFactory : IDbContextFactory<SmartDbContext>
    {
        public SmartDbContext CreateDbContext() => CreateContext();
    }
}
