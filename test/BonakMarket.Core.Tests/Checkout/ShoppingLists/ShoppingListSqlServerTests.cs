using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Moq;
using NUnit.Framework;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Checkout.ShoppingLists;
using BonakMarket.Core.Common;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Security;
using BonakMarket.Core.Stores;
using BonakMarket.Data;
using BonakMarket.Data.Providers;
using BonakMarket.Engine;

namespace BonakMarket.Core.Tests.Checkout.ShoppingLists;

/// <summary>Opt-in verification against an isolated, local SQL Server database using the native Core model.</summary>
[TestFixture]
[Category("ShoppingLists.SqlServer")]
[NonParallelizable]
public sealed class ShoppingListSqlServerTests : ServiceTestBase
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private DataSettings _previousSettings;
    private string _database;
    private string _masterConnection;
    private bool _ownsDatabase;
    private Customer _owner;
    private Customer _other;
    private int _storeId;
    private int _otherStoreId;
    private int _productId;
    private ShoppingListService _lists;

    [OneTimeSetUp]
    public async Task SetUpSqlAsync()
    {
        string connection = Environment.GetEnvironmentVariable("BONAK_SHOPPING_LIST_TEST_SQLSERVER");
        if (string.IsNullOrWhiteSpace(connection))
            Assert.Ignore("Set BONAK_SHOPPING_LIST_TEST_SQLSERVER to an isolated local SQL Server connection string.");

        var builder = new SqlConnectionStringBuilder(connection);
        string host = builder.DataSource.ToLowerInvariant();
        if (host.StartsWith("tcp:", StringComparison.Ordinal))
            host = host[4..];
        host = host.Split(',', '\\')[0];

        if (host is not ("localhost" or "127.0.0.1" or "." or "(local)" or "(localdb)"))
            Assert.Fail("Shopping list integration tests accept local SQL Server only.");

        _database = "BonakShoppingListTest_" + Guid.NewGuid().ToString("N");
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
                TenantName = "ShoppingListTest",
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
            _owner = NewCustomer("owner@example.test", role, now);
            _other = NewCustomer("other@example.test", role, now);
            var product = new Product { Name = "Test product", Published = true,
                Visibility = ProductVisibility.Full, ProductType = ProductType.SimpleProduct };
            db.Stores.AddRange(store, otherStore);
            db.Customers.AddRange(_owner, _other);
            db.Products.Add(product);
            await db.SaveChangesAsync(Ct);
            _storeId = store.Id;
            _otherStoreId = otherStore.Id;
            _productId = product.Id;

            var factory = new Mock<IDbContextFactory<SmartDbContext>>();
            factory.Setup(x => x.CreateDbContextAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => CreateContext());
            var permissions = new Mock<IPermissionService>();
            permissions.Setup(x => x.AuthorizeAsync(It.IsAny<string>(), It.IsAny<Customer>(), It.IsAny<bool>()))
                .ReturnsAsync(true);
            _lists = new ShoppingListService(factory.Object, permissions.Object,
                Mock.Of<IAclService>(), Mock.Of<IStoreMappingService>());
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
                if (!_database.StartsWith("BonakShoppingListTest_", StringComparison.Ordinal))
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
    public async Task Private_lists_are_isolated_and_repeated_selection_sets_quantity()
    {
        var list = await _lists.CreateAsync(_owner, _storeId, "Weekly", Ct);
        var otherList = await _lists.CreateAsync(_other, _storeId, "Weekly", Ct);
        var storeList = await _lists.CreateAsync(_owner, _otherStoreId, "Weekly", Ct);

        var disabled = new ShoppingListNotificationPreferences(false, false, false);
        var enabled = new ShoppingListNotificationPreferences(true, true, false);
        Assert.That(await _lists.GetNotificationPreferencesAsync(_owner, _storeId, list.Id, Ct), Is.EqualTo(disabled));
        Assert.That(await _lists.SetNotificationPreferencesAsync(_owner, _storeId, list.Id, enabled, Ct), Is.EqualTo(enabled));
        Assert.That(await _lists.GetNotificationPreferencesAsync(_owner, _storeId, list.Id, Ct), Is.EqualTo(enabled));
        var updated = (await _lists.GetAsync(_owner, _storeId, list.Id, 0, 20, Ct)).Summary.UpdatedOnUtc;
        await _lists.SetNotificationPreferencesAsync(_owner, _storeId, list.Id, enabled, Ct);
        Assert.That((await _lists.GetAsync(_owner, _storeId, list.Id, 0, 20, Ct)).Summary.UpdatedOnUtc, Is.EqualTo(updated));
        Assert.That(await _lists.GetNotificationPreferencesAsync(_other, _storeId, otherList.Id, Ct), Is.EqualTo(disabled));
        Assert.That(await _lists.GetNotificationPreferencesAsync(_owner, _otherStoreId, storeList.Id, Ct), Is.EqualTo(disabled));
        Assert.That(Assert.ThrowsAsync<ShoppingListException>(() =>
            _lists.GetNotificationPreferencesAsync(_other, _storeId, list.Id, Ct)).Error, Is.EqualTo(ShoppingListError.NotFound));
        Assert.That(Assert.ThrowsAsync<ShoppingListException>(() =>
            _lists.SetNotificationPreferencesAsync(_owner, _otherStoreId, list.Id, disabled, Ct)).Error, Is.EqualTo(ShoppingListError.NotFound));
        Assert.That(await _lists.GetNotificationPreferencesAsync(_owner, _storeId, list.Id, Ct), Is.EqualTo(enabled));
        await _lists.SetNotificationPreferencesAsync(_owner, _storeId, list.Id, disabled, Ct);
        Assert.That(await _lists.GetNotificationPreferencesAsync(_owner, _storeId, list.Id, Ct), Is.EqualTo(disabled));

        var duplicate = Assert.ThrowsAsync<ShoppingListException>(() => _lists.CreateAsync(_owner, _storeId, " weekly ", Ct));
        Assert.That(duplicate.Error, Is.EqualTo(ShoppingListError.DuplicateName));

        var first = await _lists.SetItemAsync(_owner, _storeId, list.Id, _productId, 2, [], Ct);
        var second = await _lists.SetItemAsync(_owner, _storeId, list.Id, _productId, 5, [], Ct);
        Assert.That(second.Id, Is.EqualTo(first.Id));
        Assert.That(second.Quantity, Is.EqualTo(5));

        var page = await _lists.ListAsync(_owner, _storeId, 0, 20, Ct);
        Assert.That(page.TotalCount, Is.EqualTo(1));
        Assert.That(page.Single().ItemCount, Is.EqualTo(1));
        var details = await _lists.GetAsync(_owner, _storeId, list.Id, 0, 20, Ct);
        Assert.That(details.Items.Single().Quantity, Is.EqualTo(5));

        var deniedCustomer = Assert.ThrowsAsync<ShoppingListException>(() => _lists.GetAsync(_other, _storeId, list.Id, 0, 20, Ct));
        Assert.That(deniedCustomer.Error, Is.EqualTo(ShoppingListError.NotFound));
        var deniedStore = Assert.ThrowsAsync<ShoppingListException>(() => _lists.GetAsync(_owner, _otherStoreId, list.Id, 0, 20, Ct));
        Assert.That(deniedStore.Error, Is.EqualTo(ShoppingListError.NotFound));
        var deniedItem = Assert.ThrowsAsync<ShoppingListException>(() => _lists.DeleteItemAsync(_other, _storeId, otherList.Id, first.Id, Ct));
        Assert.That(deniedItem.Error, Is.EqualTo(ShoppingListError.NotFound));

        var invalidVariant = Assert.ThrowsAsync<ShoppingListException>(() =>
            _lists.SetItemAsync(_owner, _storeId, list.Id, _productId, 1, [new(999, 999)], Ct));
        Assert.That(invalidVariant.Error, Is.EqualTo(ShoppingListError.InvalidSelection));

        var renamed = await _lists.RenameAsync(_owner, _storeId, list.Id, "Monthly", Ct);
        Assert.That(renamed.Name, Is.EqualTo("Monthly"));
        Assert.That(renamed.ItemCount, Is.EqualTo(1));
        var copied = await _lists.GetForCartAsync(_owner, _storeId, list.Id, null, Ct);
        Assert.That(copied.Single().Id, Is.EqualTo(first.Id));

        await _lists.DeleteAsync(_owner, _storeId, list.Id, Ct);
        await using var db = CreateContext();
        Assert.That(await db.ShoppingListItems.AnyAsync(x => x.ShoppingListId == list.Id, Ct), Is.False);
        Assert.That(await db.ShoppingLists.AnyAsync(x => x.Id == otherList.Id, Ct), Is.True);
        Assert.That(await db.ShoppingLists.AnyAsync(x => x.Id == storeList.Id, Ct), Is.True);
        Assert.That(await db.ShoppingCartItems.AnyAsync(x => x.CustomerId == _owner.Id, Ct), Is.False);
    }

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
