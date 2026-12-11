using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using FluentMigrator;
using FluentMigrator.Infrastructure;
using FluentMigrator.Runner;
using FluentMigrator.Runner.Conventions;
using Moq;
using NUnit.Framework;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Data;
using BonakMarket.Data.Providers;
using BonakMarket.Engine;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;
using BonakMarket.ERP.Services;
using BonakMarket.ERP.Migrations;

namespace BonakMarket.Core.Tests.ERP;

// The same scenarios run on both native fresh-install schema and actual ERP upgrade migrations.
[TestFixture(false)]
[TestFixture(true)]
[Category("ERP.SqlServer")]
[NonParallelizable]
public sealed class ErpSqlWorkflowTests(bool migrated) : ServiceTestBase
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private readonly ErpProtectedMetadata _metadata = new(new EphemeralDataProtectionProvider());
    private DataSettings _previousSettings;
    private string _database;
    private string _masterConnection;
    private string _connection;
    private bool _ownsDatabase;

    [OneTimeSetUp]
    public async Task CreateIsolatedDatabaseAsync()
    {
        var configured = Environment.GetEnvironmentVariable("BONAK_ERP_TEST_SQLSERVER");
        if (string.IsNullOrWhiteSpace(configured))
            Assert.Ignore("Set BONAK_ERP_TEST_SQLSERVER to an isolated local SQL Server connection string.");

        var builder = new SqlConnectionStringBuilder(configured);
        // Never create or drop databases on a remote/production host from a test fixture.
        var host = builder.DataSource.ToLowerInvariant();
        if (host.StartsWith("tcp:", StringComparison.Ordinal)) host = host[4..];
        host = host.Split(',', '\\')[0];
        if (host is not ("localhost" or "127.0.0.1" or "." or "(local)" or "(localdb)"))
            Assert.Fail("ERP integration tests accept local SQL Server only.");

        _database = "BonakErpTest_" + Guid.NewGuid().ToString("N");
        builder.InitialCatalog = "master";
        builder.Pooling = false;
        builder.Enlist = false;
        builder.MultipleActiveResultSets = true;
        _masterConnection = builder.ConnectionString;
        builder.InitialCatalog = _database;
        _connection = builder.ConnectionString;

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

            var factory = DbFactory.Load("sqlserver", new DefaultTypeScanner());
            DataSettings.Instance = new DataSettings
            {
                AppVersion = BonakMarketVersion.Version,
                ConnectionString = _connection,
                TenantName = "ERPTest",
                DbFactory = factory
            };
            await using var db = CreateContext(!migrated);
            Assert.That(await db.Database.EnsureCreatedAsync(Ct), Is.True);
            if (migrated) ApplyErpMigrations();
        }
        catch
        {
            await DropDatabaseAsync();
            throw;
        }
    }

    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        try
        {
            if (_ownsDatabase)
            {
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
            if (_previousSettings != null) DataSettings.Instance = _previousSettings;
        }
    }

    private SmartDbContext CreateContext(bool includeErp = true)
    {
        var builder = new DbContextOptionsBuilder<SmartDbContext>().UseDbFactory(factory =>
        {
            factory.AddModelAssembly(typeof(SmartDbContext).Assembly);
            if (includeErp) factory.AddModelAssembly(typeof(ErpConnection).Assembly);
        });
        return new SmartDbContext((DbContextOptions<SmartDbContext>)builder.Options);
    }

    private void ApplyErpMigrations()
    {
        using var services = new ServiceCollection()
            .AddFluentMigratorCore()
            .ConfigureRunner(r => r.AddSqlServer().WithGlobalConnectionString(_connection)
                .ScanIn(typeof(ErpConnection).Assembly).For.Migrations())
            .BuildServiceProvider();
        using var scope = services.CreateScope();
        var runner = (MigrationRunner)scope.ServiceProvider.GetRequiredService<IMigrationRunner>();
        var conventions = scope.ServiceProvider.GetRequiredService<IMigrationRunnerConventions>();
        var versions = scope.ServiceProvider.GetRequiredService<IVersionLoader>();
        versions.LoadVersionInfo();
        Migration[] migrations = [new Initial(), new ConnectionSettings(), new Operations(), new SourceIdentity(), new CustomerMapping(), new CustomerMonitoring()];
        foreach (var migration in migrations)
        {
            var info = conventions.GetMigrationInfoForMigration(migration);
            runner.ApplyMigrationUp(info, true);
        }
        versions.LoadVersionInfo();
        Assert.That(versions.VersionInfo.AppliedMigrations().Count(), Is.EqualTo(migrations.Length));
    }

    private async Task<(int CustomerId, string Company)> SeedAsync()
    {
        await using var db = CreateContext();
        var suffix = Guid.NewGuid().ToString("N");
        var customer = new Customer
        {
            Active = true, Username = "erp-test-" + suffix, FirstName = "Local",
            LastName = "Customer", NationalCode = ErpCustomerTestData.NationalCode,
            Email = "test-" + suffix + "@accounts.invalid",
            CreatedOnUtc = DateTime.UtcNow, LastActivityDateUtc = DateTime.UtcNow
        };
        customer.CustomerRoleMappings.Add(new CustomerRoleMapping
        {
            CustomerRole = new CustomerRole { Name = "Registered", SystemName = SystemCustomerRoleNames.Registered, Active = true }
        });
        db.Customers.Add(customer);
        var connection = ErpCustomerTestData.Connection(true);
        connection.CompanyCode = suffix;
        db.Set<ErpConnection>().Add(connection);
        await db.SaveChangesAsync(Ct);
        db.Set<ErpOperationConfiguration>().Add(new ErpOperationConfiguration
        {
            CompanyCode = suffix, ConnectionId = connection.Id, Operation = "Customers", Enabled = true
        });
        await db.SaveChangesAsync(Ct);
        return (customer.Id, suffix);
    }

    private static ErpCustomerMappingService Service(SmartDbContext db, Mock<IErpCustomerProvider> provider, string phone = ErpCustomerTestData.Mobile)
    {
        var profiles = new Mock<IStorefrontSmsProfileService>();
        profiles.Setup(x => x.GetVerifiedPhoneAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(phone);
        profiles.Setup(x => x.IsProfileIncompleteAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var resolver = new ErpProviderResolver(new IErpProvider[] { provider.Object });
        return new ErpCustomerMappingService(db, new ErpOperationRouter(db, resolver), resolver,
            new ErpOperationLock(db), new ErpLocalCustomerReader(db, new[] { profiles.Object }));
    }

    private static Mock<IErpCustomerProvider> Provider(params ErpCustomer[] candidates)
    {
        var provider = new Mock<IErpCustomerProvider>(MockBehavior.Strict);
        provider.SetupGet(x => x.SystemName).Returns("Varanegar");
        provider.Setup(x => x.FindCustomerByMobileAsync(It.IsAny<ErpConnection>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<ErpCustomer>)candidates);
        provider.Setup(x => x.FindCustomerByNationalCodeAsync(It.IsAny<ErpConnection>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<ErpCustomer>)candidates);
        provider.Setup(x => x.FindCustomerByIdAsync(It.IsAny<ErpConnection>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ErpConnection _, string id, CancellationToken _) => (IReadOnlyList<ErpCustomer>)candidates.Where(x => x.ExternalId == id).ToArray());
        return provider;
    }

    private static Mock<IErpCustomerProvider> ProviderForSuccessfulCreation()
    {
        var provider = Provider();
        var created = false;
        IReadOnlyList<ErpCustomer> Rows() => created ? new[] { Existing() } : Array.Empty<ErpCustomer>();
        provider.Setup(x => x.FindCustomerByMobileAsync(It.IsAny<ErpConnection>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => Rows());
        provider.Setup(x => x.FindCustomerByNationalCodeAsync(It.IsAny<ErpConnection>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => Rows());
        provider.Setup(x => x.FindCustomerByIdAsync(It.IsAny<ErpConnection>(), "125", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => Rows());
        provider.Setup(x => x.ValidateCustomerCreation(It.IsAny<ErpConnection>(), It.IsAny<ErpCustomerWriteRequest>()));
        provider.Setup(x => x.CreateCustomerAsync(It.IsAny<ErpConnection>(), It.IsAny<ErpCustomerWriteRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                created = true;
                return new ErpCustomerWriteResult(ErpCustomerWriteStatus.Succeeded, "125", "00125", Array.Empty<ErpCustomerWriteMessage>());
            });
        return provider;
    }

    private static ErpCustomer Existing() => new()
    {
        ExternalId = "125", Code = "00125", Mobile = ErpCustomerTestData.Mobile,
        NationalCode = ErpCustomerTestData.NationalCode, FirstName = "ERP", LastName = "Customer",
        Email = "sample@example.test", ActivityName = "Test activity", Address = "Test address"
    };

    [Test]
    public async Task Given_new_customer_when_lookup_has_no_match_then_only_mapping_and_history_are_saved()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var service = Service(db, Provider());
        var result = await service.LookupCustomerAsync(customerId, company, Ct);
        Assert.That(result.Mapping.Status, Is.EqualTo(ErpCustomerSyncStatus.NotFound));
        Assert.That(result.Mapping.ErpCustomerId, Is.Null);
        Assert.That(result.Mapping.NextLookupRetryUtc, Is.Null);
        var history = await service.GetHistoryAsync(result.Mapping.Id, "Succeeded", 1, Ct);
        Assert.That(history.TotalCount, Is.EqualTo(1));
        Assert.That(history.Single().Rows, Is.Zero);
        Assert.That(await db.Customers.AsNoTracking().Where(x => x.Id == customerId).Select(x => x.FirstName).SingleAsync(Ct), Is.EqualTo("Local"));
    }

    [Test]
    public async Task Given_existing_candidate_when_lookup_runs_then_manual_review_is_required_and_link_is_explicit()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var service = Service(db, Provider(Existing()));
        var lookup = await service.LookupCustomerAsync(customerId, company, Ct);
        Assert.That(lookup.Mapping.Status, Is.EqualTo(ErpCustomerSyncStatus.RequiresReview));
        Assert.That(lookup.Mapping.ErpCustomerId, Is.Null);
        await service.LinkCustomerAsync(lookup.Mapping.Id, lookup.Mapping.Revision, "125", 1, Ct);
        var linked = await service.FindMappingAsync(customerId, company, Ct);
        Assert.That(linked.Status, Is.EqualTo(ErpCustomerSyncStatus.Linked));
        Assert.That(linked.ErpCustomerId, Is.EqualTo("125"));
        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await service.UnlinkCustomerAsync(linked.Id, lookup.Mapping.Revision, 1, Ct));
        Assert.That(error.Code, Is.EqualTo("mapping_changed_reload"));
        await service.UnlinkCustomerAsync(linked.Id, linked.Revision, 1, Ct);
        Assert.That(await service.GetSyncStatusAsync(customerId, company, Ct), Is.EqualTo(ErpCustomerSyncStatus.RequiresReview));
    }

    [Test]
    public async Task Given_transient_failure_when_retry_becomes_due_then_read_recovers_without_any_write()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var provider = Provider();
        provider.Setup(x => x.FindCustomerByMobileAsync(It.IsAny<ErpConnection>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ErpIntegrationException("http_503"));
        var service = Service(db, provider);
        Assert.That(Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await service.LookupCustomerAsync(customerId, company, Ct)).Code, Is.EqualTo("http_503"));
        var failed = await service.FindMappingAsync(customerId, company, Ct);
        Assert.That(failed.Status, Is.EqualTo(ErpCustomerSyncStatus.Failed));
        Assert.That(failed.NextLookupRetryUtc, Is.Not.Null);
        await db.Set<ErpCustomerMapping>().Where(x => x.Id == failed.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.NextLookupRetryUtc, (DateTime?)DateTime.UtcNow.AddSeconds(-1)), Ct);
        await using var retryDb = CreateContext();
        var retry = Service(retryDb, Provider());
        await retry.RetryLookupAsync(failed.Id, failed.Revision, Ct);
        var recovered = await retry.FindMappingAsync(customerId, company, Ct);
        Assert.Multiple(() =>
        {
            Assert.That(recovered.Status, Is.EqualTo(ErpCustomerSyncStatus.NotFound));
            Assert.That(recovered.LookupAttemptCount, Is.EqualTo(2));
            Assert.That(recovered.NextLookupRetryUtc, Is.Null);
        });
        var history = await retry.GetHistoryAsync(failed.Id, null, 1, Ct);
        Assert.That(history.Select(x => x.Status), Is.EqualTo(new[] { "Succeeded", "Failed" }));
    }

    [Test]
    public async Task Given_uncertain_creation_when_ensure_is_repeated_then_no_second_write_is_sent()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var provider = Provider();
        provider.Setup(x => x.ValidateCustomerCreation(It.IsAny<ErpConnection>(), It.IsAny<ErpCustomerWriteRequest>()));
        provider.Setup(x => x.CreateCustomerAsync(It.IsAny<ErpConnection>(), It.IsAny<ErpCustomerWriteRequest>(), It.IsAny<CancellationToken>()))
            .Returns(async (ErpConnection _, ErpCustomerWriteRequest request, CancellationToken token) =>
            {
                await using var observer = CreateContext();
                var persisted = await observer.Set<ErpCustomerMapping>().AsNoTracking()
                    .SingleAsync(x => x.CustomerId == customerId, token);
                Assert.That(persisted.Status, Is.EqualTo(ErpCustomerSyncStatus.PendingCreation));
                Assert.That(request.ReferenceCode, Is.EqualTo(persisted.ReferenceCode));
                throw new ErpIntegrationException("customer_write_outcome_unknown");
            });
        var service = Service(db, provider);
        var input = ErpCustomerTestData.WriteRequest();
        Assert.That(Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await service.EnsureCustomerAsync(customerId, company, input, Ct)).Code, Is.EqualTo("customer_write_outcome_unknown"));
        Assert.That(Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await service.EnsureCustomerAsync(customerId, company, input, Ct)).Code, Is.EqualTo("customer_write_reconciliation_required"));
        var row = await service.FindMappingAsync(customerId, company, Ct);
        Assert.That(row.Status, Is.EqualTo(ErpCustomerSyncStatus.RequiresReview));
        Assert.That(row.NextLookupRetryUtc, Is.Null);
        provider.Verify(x => x.CreateCustomerAsync(It.IsAny<ErpConnection>(), It.IsAny<ErpCustomerWriteRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Given_linked_customer_when_preview_is_requested_then_native_profile_and_mapping_stay_unchanged()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var guild = new Guild { Code = Guid.NewGuid().ToString("N"), Title = "Test activity", IsActive = true, CreatedOnUtc = DateTime.UtcNow };
        // Isolate activity title from other fixture cases.
        guild.Title += " " + company;
        db.Guilds.Add(guild);
        await db.SaveChangesAsync(Ct);
        var service = Service(db, Provider(Existing() with { ActivityName = guild.Title }));
        var lookup = await service.LookupCustomerAsync(customerId, company, Ct);
        await service.LinkCustomerAsync(lookup.Mapping.Id, lookup.Mapping.Revision, "125", 1, Ct);
        var linked = await service.FindMappingAsync(customerId, company, Ct);
        var preview = await service.GetProfilePreviewAsync(customerId, company, Ct, linked.SourceCode, linked.Revision);
        Assert.That(preview.SuggestedGuildId, Is.EqualTo(guild.Id));
        Assert.That(preview.Fields.Single(x => x.Field == "Guild").Status, Is.EqualTo(ErpProfileFieldStatus.RequiresReview));
        Assert.That(preview.Fields.Single(x => x.Field == "FirstName").Status, Is.EqualTo(ErpProfileFieldStatus.Conflict));
        var after = await service.FindMappingAsync(customerId, company, Ct);
        Assert.That(after.Revision, Is.EqualTo(linked.Revision));
        var native = await db.Customers.AsNoTracking().SingleAsync(x => x.Id == customerId, Ct);
        Assert.That(native.FirstName, Is.EqualTo("Local"));
        Assert.That(native.GuildId, Is.Null);
    }

    [Test]
    public async Task Given_confirmed_creation_when_ensure_repeats_then_same_mapping_is_returned_without_post()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var provider = ProviderForSuccessfulCreation();
        var service = Service(db, provider);
        var first = await service.EnsureCustomerAsync(customerId, company, ErpCustomerTestData.WriteRequest(), Ct);
        var second = await service.EnsureCustomerAsync(customerId, company, null, Ct);
        Assert.That(second.Id, Is.EqualTo(first.Id));
        Assert.That(second.ErpCustomerId, Is.EqualTo("125"));
        Assert.That(second.Status, Is.EqualTo(ErpCustomerSyncStatus.Linked));
        Assert.That(second.ReferenceCode, Is.EqualTo(first.ReferenceCode));
        provider.Verify(x => x.CreateCustomerAsync(It.IsAny<ErpConnection>(), It.IsAny<ErpCustomerWriteRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        var history = await service.GetHistoryAsync(first.Id, "Succeeded", 1, Ct);
        Assert.That(history.Single().Operation, Is.EqualTo("CustomerCreate"));
    }

    [Test]
    public async Task Cancelled_retry_and_stale_revision_cannot_replay_a_lookup()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var provider = Provider();
        provider.Setup(x => x.FindCustomerByMobileAsync(It.IsAny<ErpConnection>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ErpIntegrationException("timeout"));
        var service = Service(db, provider);
        Assert.ThrowsAsync<ErpIntegrationException>(async () => await service.LookupCustomerAsync(customerId, company, Ct));
        var failed = await service.FindMappingAsync(customerId, company, Ct);
        await service.CancelLookupRetryAsync(failed.Id, failed.Revision, Ct);
        await service.RetryLookupAsync(failed.Id, failed.Revision, Ct);
        var row = await service.FindMappingAsync(customerId, company, Ct);
        Assert.That(row.NextLookupRetryUtc, Is.Null);
        Assert.That(row.LookupAttemptCount, Is.EqualTo(1));
        provider.Verify(x => x.FindCustomerByMobileAsync(It.IsAny<ErpConnection>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Preview_rejects_missing_link_and_current_identity_mismatch()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var service = Service(db, Provider(Existing()));
        Assert.That(Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await service.GetProfilePreviewAsync(customerId, company, Ct)).Code, Is.EqualTo("erp_profile_link_required"));
        var lookup = await service.LookupCustomerAsync(customerId, company, Ct);
        await service.LinkCustomerAsync(lookup.Mapping.Id, lookup.Mapping.Revision, "125", 1, Ct);
        var changed = Service(db, Provider());
        Assert.That(Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await changed.GetProfilePreviewAsync(customerId, company, Ct)).Code, Is.EqualTo("erp_customer_identity_conflict"));
    }

    [Test]
    public async Task Missing_verified_phone_or_superadmin_is_ineligible_before_lookup()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var provider = Provider();
        Assert.That(Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await Service(db, provider, null).LookupCustomerAsync(customerId, company, Ct)).Code,
            Is.EqualTo("verified_phone_required"));
        db.Set<CustomerRoleMapping>().Add(new CustomerRoleMapping
        {
            CustomerId = customerId,
            CustomerRole = new CustomerRole { Name = "Superadmin", SystemName = SystemCustomerRoleNames.SuperAdministrators, Active = true }
        });
        await db.SaveChangesAsync(Ct);
        Assert.That(Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await Service(db, provider).LookupCustomerAsync(customerId, company, Ct)).Code,
            Is.EqualTo("local_customer_ineligible"));
        Assert.That(await db.Set<ErpCustomerMapping>().AnyAsync(x => x.CustomerId == customerId, Ct), Is.False);
        provider.Verify(x => x.FindCustomerByMobileAsync(It.IsAny<ErpConnection>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Purchase_preparation_without_creation_data_checks_absence_but_does_not_write_to_erp()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var provider = Provider();
        var service = Service(db, provider);

        var result = await service.PrepareForPurchaseAsync(customerId, company, "test-source", null, Ct);

        Assert.That(result.Status, Is.EqualTo(ErpPurchaseCustomerStatus.CreationDataRequired));
        Assert.That(result.Link, Is.Null);
        var row = await service.FindMappingAsync(customerId, company, Ct);
        Assert.That(row.Status, Is.EqualTo(ErpCustomerSyncStatus.NotFound));
        Assert.That(row.ErpCustomerId, Is.Null);
        provider.Verify(x => x.CreateCustomerAsync(It.IsAny<ErpConnection>(), It.IsAny<ErpCustomerWriteRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Purchase_preparation_uses_source_pin_before_any_customer_lookup()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var provider = Provider();
        var result = await Service(db, provider).PrepareForPurchaseAsync(customerId, company,
            "obsolete-source", ErpCustomerTestData.WriteRequest(), Ct);

        Assert.That(result.Status, Is.EqualTo(ErpPurchaseCustomerStatus.ConfigurationRequired));
        Assert.That(result.ErrorCode, Is.EqualTo("operation_connection_mismatch"));
        Assert.That(result.Link, Is.Null);
        Assert.That(await db.Set<ErpCustomerMapping>().AnyAsync(x => x.CustomerId == customerId, Ct), Is.False);
        provider.Verify(x => x.FindCustomerByMobileAsync(It.IsAny<ErpConnection>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Purchase_preparation_requires_review_for_existing_unlinked_customer_even_with_creation_data()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var provider = Provider(Existing());
        var result = await Service(db, provider).PrepareForPurchaseAsync(customerId, company,
            "test-source", ErpCustomerTestData.WriteRequest(), Ct);

        Assert.That(result.Status, Is.EqualTo(ErpPurchaseCustomerStatus.ReviewRequired));
        Assert.That(result.Link, Is.Null);
        provider.Verify(x => x.CreateCustomerAsync(It.IsAny<ErpConnection>(), It.IsAny<ErpCustomerWriteRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Purchase_preparation_revalidates_link_and_returns_current_code_without_creating_again()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var service = Service(db, Provider(Existing()));
        var lookup = await service.LookupCustomerAsync(customerId, company, Ct);
        await service.LinkCustomerAsync(lookup.Mapping.Id, lookup.Mapping.Revision, "125", 1, Ct);
        var provider = Provider(Existing() with { Code = "NEW-125" });

        var result = await Service(db, provider).PrepareForPurchaseAsync(customerId, company, "test-source", null, Ct);

        Assert.That(result.Status, Is.EqualTo(ErpPurchaseCustomerStatus.Linked));
        Assert.That(result.Link, Is.Not.Null);
        Assert.That(result.Link.MappingId, Is.EqualTo(lookup.Mapping.Id));
        Assert.That(result.Link.CustomerId, Is.EqualTo(customerId));
        Assert.That(result.Link.SourceCode, Is.EqualTo("test-source"));
        Assert.That(result.Link.ExternalId, Is.EqualTo("125"));
        Assert.That(result.Link.ExternalCode, Is.EqualTo("NEW-125"));
        var persisted = await service.FindMappingAsync(customerId, company, Ct);
        Assert.That(result.Link.MappingRevision, Is.EqualTo(persisted.Revision));
        Assert.That(result.Link.VerifiedUtc, Is.EqualTo(persisted.LastSyncedUtc));
        provider.Verify(x => x.CreateCustomerAsync(It.IsAny<ErpConnection>(), It.IsAny<ErpCustomerWriteRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Purchase_preparation_explicitly_creates_once_and_returns_source_bound_link()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var provider = ProviderForSuccessfulCreation();
        var service = Service(db, provider);
        var input = ErpCustomerTestData.WriteRequest() with
        {
            ReferenceCode = "untrusted-reference", FirstName = "Other name",
            Mobile = "09121111111", NationalCode = "1111111111"
        };

        var first = await service.PrepareForPurchaseAsync(customerId, company, "test-source", input, Ct);
        var second = await service.PrepareForPurchaseAsync(customerId, company, "test-source", input, Ct);

        Assert.That(first.Status, Is.EqualTo(ErpPurchaseCustomerStatus.Linked));
        Assert.That(second.Status, Is.EqualTo(ErpPurchaseCustomerStatus.Linked));
        Assert.That(first.Link.MappingId, Is.EqualTo(second.Link.MappingId));
        var row = await service.FindMappingAsync(customerId, company, Ct);
        provider.Verify(x => x.CreateCustomerAsync(It.IsAny<ErpConnection>(),
            It.Is<ErpCustomerWriteRequest>(r => r.ReferenceCode == row.ReferenceCode && r.FirstName == "Local" &&
                r.Mobile == ErpCustomerTestData.Mobile && r.NationalCode == ErpCustomerTestData.NationalCode),
            It.IsAny<CancellationToken>()), Times.Once);
        provider.Verify(x => x.CreateCustomerAsync(It.IsAny<ErpConnection>(), It.IsAny<ErpCustomerWriteRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Purchase_preparation_distinguishes_preflight_outage_from_uncertain_post_readback()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var provider = Provider();
        provider.Setup(x => x.FindCustomerByMobileAsync(It.IsAny<ErpConnection>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ErpIntegrationException("http_503"));
        var service = Service(db, provider);
        var input = ErpCustomerTestData.WriteRequest();
        var preflight = await service.PrepareForPurchaseAsync(customerId, company, "test-source", input, Ct);
        Assert.That(preflight.Status, Is.EqualTo(ErpPurchaseCustomerStatus.Unavailable));
        Assert.That(preflight.Link, Is.Null);

        provider.Setup(x => x.FindCustomerByMobileAsync(It.IsAny<ErpConnection>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<ErpCustomer>)Array.Empty<ErpCustomer>());
        provider.Setup(x => x.ValidateCustomerCreation(It.IsAny<ErpConnection>(), It.IsAny<ErpCustomerWriteRequest>()));
        provider.Setup(x => x.CreateCustomerAsync(It.IsAny<ErpConnection>(), It.IsAny<ErpCustomerWriteRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ErpCustomerWriteResult(ErpCustomerWriteStatus.Succeeded, "125", "00125", Array.Empty<ErpCustomerWriteMessage>()));
        provider.Setup(x => x.FindCustomerByIdAsync(It.IsAny<ErpConnection>(), "125", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ErpIntegrationException("http_503"));

        var uncertain = await service.PrepareForPurchaseAsync(customerId, company, "test-source", input, Ct);
        Assert.That(uncertain.Status, Is.EqualTo(ErpPurchaseCustomerStatus.ReviewRequired));
        Assert.That(uncertain.ErrorCode, Is.EqualTo("customer_write_outcome_unknown"));
        Assert.That(uncertain.Link, Is.Null);
        var repeat = await service.PrepareForPurchaseAsync(customerId, company, "test-source", input, Ct);
        Assert.That(repeat.Status, Is.EqualTo(ErpPurchaseCustomerStatus.ReviewRequired));
        Assert.That(repeat.ErrorCode, Is.EqualTo("customer_write_reconciliation_required"));
        provider.Verify(x => x.CreateCustomerAsync(It.IsAny<ErpConnection>(), It.IsAny<ErpCustomerWriteRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Purchase_preparation_rejects_invalid_national_code_before_remote_access()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        await db.Customers.Where(x => x.Id == customerId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.NationalCode, "1111111111"), Ct);
        var provider = Provider();
        var result = await Service(db, provider).PrepareForPurchaseAsync(customerId, company, "test-source", null, Ct);

        Assert.That(result.Status, Is.EqualTo(ErpPurchaseCustomerStatus.ProfileRequired));
        Assert.That(result.Link, Is.Null);
        Assert.That(await db.Set<ErpCustomerMapping>().AnyAsync(x => x.CustomerId == customerId, Ct), Is.False);
        provider.Verify(x => x.FindCustomerByMobileAsync(It.IsAny<ErpConnection>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Purchase_preparation_requires_review_if_current_external_codes_disagree()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var service = Service(db, Provider(Existing()));
        var lookup = await service.LookupCustomerAsync(customerId, company, Ct);
        await service.LinkCustomerAsync(lookup.Mapping.Id, lookup.Mapping.Revision, "125", 1, Ct);
        var provider = Provider(Existing());
        provider.Setup(x => x.FindCustomerByNationalCodeAsync(It.IsAny<ErpConnection>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<ErpCustomer>)new[] { Existing() with { Code = "DIFFERENT" } });

        var result = await Service(db, provider).PrepareForPurchaseAsync(customerId, company, "test-source", null, Ct);

        Assert.That(result.Status, Is.EqualTo(ErpPurchaseCustomerStatus.ReviewRequired));
        Assert.That(result.Link, Is.Null);
        Assert.That(await service.GetSyncStatusAsync(customerId, company, Ct), Is.EqualTo(ErpCustomerSyncStatus.RequiresReview));
    }

    [Test]
    public async Task Purchase_preparation_does_not_override_disabled_provider_writes()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        var provider = Provider();
        provider.Setup(x => x.ValidateCustomerCreation(It.IsAny<ErpConnection>(), It.IsAny<ErpCustomerWriteRequest>()))
            .Throws(new ErpIntegrationException("erp_customer_writes_disabled"));

        var result = await Service(db, provider).PrepareForPurchaseAsync(customerId, company, "test-source",
            ErpCustomerTestData.WriteRequest(), Ct);

        Assert.That(result.Status, Is.EqualTo(ErpPurchaseCustomerStatus.ConfigurationRequired));
        Assert.That(result.Link, Is.Null);
        provider.Verify(x => x.CreateCustomerAsync(It.IsAny<ErpConnection>(), It.IsAny<ErpCustomerWriteRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Purchase_preparation_does_not_join_checkout_database_transaction()
    {
        var (customerId, company) = await SeedAsync();
        await using var db = CreateContext();
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        var provider = Provider();

        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await Service(db, provider).PrepareForPurchaseAsync(customerId, company, "test-source", null, Ct));

        Assert.That(error.Code, Is.EqualTo("erp_independent_unit_of_work_required"));
        provider.Verify(x => x.FindCustomerByMobileAsync(It.IsAny<ErpConnection>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        await transaction.RollbackAsync(Ct);
    }

    [Test]
    public async Task Mapping_fk_rejects_nonexistent_local_customer()
    {
        await using var db = CreateContext();
        db.Set<ErpCustomerMapping>().Add(new ErpCustomerMapping
        {
            CustomerId = int.MaxValue, CompanyCode = "test", SourceCode = "test",
            ReferenceCode = Guid.NewGuid().ToString("N"), CreatedOnUtc = DateTime.UtcNow, UpdatedOnUtc = DateTime.UtcNow
        });
        Assert.ThrowsAsync<DbUpdateException>(async () => await db.SaveChangesAsync(Ct));
    }

    [Test]
    public async Task Mapping_constraints_allow_pending_nulls_but_block_duplicate_external_ownership()
    {
        var first = await SeedAsync();
        var second = await SeedAsync();
        await using var db = CreateContext();
        var now = DateTime.UtcNow;
        ErpCustomerMapping Mapping(int id) => new()
        {
            CustomerId = id, CompanyCode = first.Company, SourceCode = "test-source",
            ReferenceCode = Guid.NewGuid().ToString("N"), CreatedOnUtc = now, UpdatedOnUtc = now
        };
        var a = Mapping(first.CustomerId);
        var b = Mapping(second.CustomerId);
        db.Set<ErpCustomerMapping>().AddRange(a, b);
        await db.SaveChangesAsync(Ct);
        a.ErpCustomerId = "125";
        await db.SaveChangesAsync(Ct);
        b.ErpCustomerId = "125";
        Assert.ThrowsAsync<DbUpdateException>(async () => await db.SaveChangesAsync(Ct));
    }

    [Test]
    public async Task Company_lock_prevents_concurrent_erp_work_across_contexts()
    {
        var company = Guid.NewGuid().ToString("N");
        await using var first = CreateContext();
        await using var second = CreateContext();
        await using var lease = await new ErpOperationLock(first).AcquireAsync(ErpOperationLock.ProductsKey(company), Ct);
        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
        {
            await using var unexpected = await new ErpOperationLock(second).AcquireAsync(ErpOperationLock.ProductsKey(company), Ct);
        });
        Assert.That(error.Code, Is.EqualTo("operation_already_running"));
    }

    [Test]
    public async Task Sales_intent_is_durable_before_submit_and_document_evidence_survives_a_new_scope()
    {
        var (_, company) = await SeedAsync();
        await using var db = CreateContext();
        var connection = await db.Set<ErpConnection>().AsNoTracking().SingleAsync(x => x.CompanyCode == company, Ct);
        var reference = Guid.NewGuid();
        var order = new ErpOrderRequest(reference, "BM-101", new DateOnly(2024, 3, 20), 125,
            new[] { new ErpOrderLine(50, 12m) });
        var evidence = ErpSalesEvidencePolicy.Create(connection, "CreateOrder", reference, order, order, 42, 1);
        var journal = new ErpSalesWriteJournal(db, _metadata);
        await using (var lease = await new ErpOperationLock(db).AcquireAsync(ErpOperationLock.ProductsKey(company), Ct))
        {
            await journal.ExecuteAsync(connection, evidence, async token =>
            {
                await using var observer = CreateContext();
                var pending = await new ErpSalesWriteJournal(observer, _metadata).GetEvidenceAsync(company, connection.SourceCode, "CreateOrder", reference, token);
                Assert.That(pending.Status.Status, Is.EqualTo("Pending"));
                Assert.That(pending.Evidence.LocalOrderId, Is.EqualTo(42));
                Assert.That(pending.Evidence.RequestFingerprint, Is.EqualTo(evidence.RequestFingerprint));
                return new ErpSalesWriteResult(true, new[] { new ErpSalesWriteDocument(101, "201", "Order") }, null);
            }, Ct);
        }

        await using var readDb = CreateContext();
        var saved = await new ErpSalesWriteJournal(readDb, _metadata).GetEvidenceAsync(company, connection.SourceCode, "CreateOrder", reference, Ct);
        Assert.That(saved.Status.Status, Is.EqualTo("ReportedSuccess"));
        Assert.That(saved.Evidence.Documents.Single().Id, Is.EqualTo(101));
        Assert.That(saved.Evidence.ExpectedQuantities.Single(), Is.EqualTo(new ErpOrderQuantity(50, 12m)));
        Assert.That(Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await new ErpSalesWriteJournal(readDb, _metadata).GetEvidenceAsync(company, "different-source", "CreateOrder", reference, Ct)).Code,
            Is.EqualTo("sales_evidence_source_mismatch"));

        var (_, otherCompany) = await SeedAsync();
        await using var otherDb = CreateContext();
        var other = await otherDb.Set<ErpConnection>().AsNoTracking().SingleAsync(x => x.CompanyCode == otherCompany, Ct);
        var otherEvidence = ErpSalesEvidencePolicy.Create(other, "CreateOrder", reference, order, order, 42, 1);
        await using var otherLease = await new ErpOperationLock(otherDb).AcquireAsync(ErpOperationLock.ProductsKey(otherCompany), Ct);
        bool submitted = false;
        Assert.That(Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await new ErpSalesWriteJournal(otherDb, _metadata).ExecuteAsync(other, otherEvidence, _ =>
            {
                submitted = true;
                return Task.FromResult(new ErpSalesWriteResult(true, Array.Empty<ErpSalesWriteDocument>(), null));
            }, Ct)).Code, Is.EqualTo("sales_write_already_attempted"));
        Assert.That(submitted, Is.False);
    }

    [Test]
    public async Task Sales_unknown_outcome_preserves_evidence_and_blocks_replay()
    {
        var (_, company) = await SeedAsync();
        await using var db = CreateContext();
        var connection = await db.Set<ErpConnection>().AsNoTracking().SingleAsync(x => x.CompanyCode == company, Ct);
        var reference = Guid.NewGuid();
        var order = new ErpOrderRequest(reference, "BM-102", new DateOnly(2024, 3, 20), 125,
            new[] { new ErpOrderLine(50, 12m) });
        var evidence = ErpSalesEvidencePolicy.Create(connection, "CreateOrder", reference, order, order, null, null);
        var journal = new ErpSalesWriteJournal(db, _metadata);
        await using var lease = await new ErpOperationLock(db).AcquireAsync(ErpOperationLock.ProductsKey(company), Ct);

        Assert.That(Assert.ThrowsAsync<ErpIntegrationException>(async () => await journal.ExecuteAsync(connection, evidence,
            _ => throw new ErpIntegrationException("timeout"), Ct)).Code, Is.EqualTo("erp_write_outcome_unknown"));
        var saved = await journal.GetEvidenceAsync(company, connection.SourceCode, "CreateOrder", reference, Ct);
        Assert.That(saved.Status.Status, Is.EqualTo("ReviewRequired"));
        Assert.That(saved.Evidence.RequestFingerprint, Is.EqualTo(evidence.RequestFingerprint));
        Assert.That(saved.Evidence.Documents, Is.Empty);

        bool submitted = false;
        Assert.That(Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await journal.ExecuteAsync(connection, evidence, _ =>
            {
                submitted = true;
                return Task.FromResult(new ErpSalesWriteResult(true, Array.Empty<ErpSalesWriteDocument>(), null));
            }, Ct)).Code, Is.EqualTo("sales_write_already_attempted"));
        Assert.That(submitted, Is.False);
    }

    [Test]
    public async Task Sales_reconciliation_observes_invoices_and_rejects_ambiguous_legacy_run()
    {
        var (_, company) = await SeedAsync();
        await using var db = CreateContext();
        var connection = await db.Set<ErpConnection>().AsNoTracking().SingleAsync(x => x.CompanyCode == company, Ct);
        foreach (var operation in new[] { "Orders", "Invoices" })
            db.Set<ErpOperationConfiguration>().Add(new ErpOperationConfiguration
            {
                CompanyCode = company, ConnectionId = connection.Id, Operation = operation, Enabled = true
            });
        await db.SaveChangesAsync(Ct);

        var reference = Guid.NewGuid();
        var order = new ErpOrderRequest(reference, "BM-103", new DateOnly(2024, 3, 20), 125,
            new[] { new ErpOrderLine(50, 12m) });
        var evidence = ErpSalesEvidencePolicy.Create(connection, "CreateOrder", reference, order, order, 43, 1);
        var journal = new ErpSalesWriteJournal(db, _metadata);
        await using (var lease = await new ErpOperationLock(db).AcquireAsync(ErpOperationLock.ProductsKey(company), Ct))
        {
            await journal.ExecuteAsync(connection, evidence, _ => Task.FromResult(new ErpSalesWriteResult(true,
                new[] { new ErpSalesWriteDocument(101, "201", "Order") }, null)), Ct);
        }

        var provider = new Mock<IErpSalesProvider>(MockBehavior.Strict);
        provider.SetupGet(x => x.SystemName).Returns(connection.Provider);
        provider.Setup(x => x.GetOrdersAsync(It.IsAny<ErpConnection>(), 0, 100, 101, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ErpPage<ErpOrderItem>(new[] { new ErpOrderItem(1, 101, 201, null, 125, 50, 12m, null, null, null) }));
        provider.Setup(x => x.GetInvoicesAsync(It.IsAny<ErpConnection>(), 0, 100, 101, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ErpPage<ErpInvoice>(new[] { new ErpInvoice(301, 401, null, 125, 101, 100m, null) }));
        var resolver = new ErpProviderResolver(new IErpProvider[] { provider.Object });
        var reconciliation = new ErpOrderReconciliationService(new ErpOperationRouter(db, resolver), resolver,
            new ErpOperationLock(db), journal);
        var verified = await reconciliation.ReconcileAsync(company, connection.SourceCode, reference, Ct);
        Assert.That(verified.Status.Status, Is.EqualTo("Reconciled"));
        Assert.That(verified.Evidence.VerifiedUtc, Is.Not.Null);
        Assert.That(verified.Evidence.Invoices.Single(), Is.EqualTo(new ErpObservedInvoice(301, 401, 101)));

        // A legacy run without metadata must not be hidden by an inner join.
        db.Set<ErpSyncRun>().Add(new ErpSyncRun
        {
            ConnectionId = connection.Id, Operation = "CreateOrder", CorrelationId = reference,
            Status = "ReportedSuccess", StartedUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync(Ct);
        Assert.That(Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await journal.GetEvidenceAsync(company, connection.SourceCode, "CreateOrder", reference, Ct)).Code,
            Is.EqualTo("sales_evidence_unavailable"));
    }


    [Test]
    public async Task Queued_order_reserves_global_reference_and_transitions_once_before_submit()
    {
        var (_, company) = await SeedAsync();
        await using var db = CreateContext();
        var connection = await db.Set<ErpConnection>().AsNoTracking().SingleAsync(x => x.CompanyCode == company, Ct);
        var reference = Guid.NewGuid();
        var order = new ErpOrderRequest(reference, "BM-43", new DateOnly(2024, 3, 20), 125,
            new[] { new ErpOrderLine(50, 12m) });
        var evidence = ErpSalesEvidencePolicy.Create(connection, "CreateOrder", reference, order, order, 43, 1) with
        {
            Dispatch = new ErpQueuedOrderDispatch(order.OrderDate, connection.Id, connection.ConfigurationVersion, Guid.NewGuid())
        };
        var journal = new ErpSalesWriteJournal(db, _metadata);
        var queued = await journal.EnqueueAsync(connection, evidence, Ct);
        Assert.That((await journal.GetEvidenceAsync(company, connection.SourceCode, "CreateOrder", reference, Ct)).Status.Status,
            Is.EqualTo("Queued"));
        var calls = 0;
        Func<CancellationToken, Task<ErpSalesWriteResult>> submit = async token =>
        {
            calls++;
            await using var observer = CreateContext();
            var pending = await new ErpSalesWriteJournal(observer, _metadata).GetEvidenceAsync(company, connection.SourceCode, "CreateOrder", reference, token);
            Assert.That(pending.Status.Status, Is.EqualTo("Pending"));
            return new(true, new[] { new ErpSalesWriteDocument(101, "201", "Order") }, null);
        };
        Assert.That(Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await journal.ExecuteAsync(connection, evidence, submit, Ct)).Code, Is.EqualTo("sales_write_already_attempted"));
        Assert.That(calls, Is.Zero);
        await journal.SubmitQueuedAsync(queued.Id, evidence, submit, Ct);
        Assert.That((await journal.GetEvidenceAsync(company, connection.SourceCode, "CreateOrder", reference, Ct)).Status.Status,
            Is.EqualTo("ReportedSuccess"));
        Assert.ThrowsAsync<ErpIntegrationException>(async () => await journal.SubmitQueuedAsync(queued.Id, evidence, submit, Ct));
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public async Task Queued_order_withdrawal_never_authorizes_submit_or_new_reservation()
    {
        var (_, company) = await SeedAsync();
        await using var db = CreateContext();
        var connection = await db.Set<ErpConnection>().AsNoTracking().SingleAsync(x => x.CompanyCode == company, Ct);
        var reference = Guid.NewGuid();
        var order = new ErpOrderRequest(reference, "BM-43", new DateOnly(2024, 3, 20), 125,
            new[] { new ErpOrderLine(50, 12m) });
        var evidence = ErpSalesEvidencePolicy.Create(connection, "CreateOrder", reference, order, order, 43, 1) with
        {
            Dispatch = new ErpQueuedOrderDispatch(order.OrderDate, connection.Id, connection.ConfigurationVersion, Guid.NewGuid())
        };
        var journal = new ErpSalesWriteJournal(db, _metadata);
        var queued = await journal.EnqueueAsync(connection, evidence, Ct);
        var queue = new ErpNativeOrderQueue(db, null, null, new ErpOperationLock(db), null, journal);
        await queue.WithdrawAsync(company, connection.SourceCode, reference, 43, 1, Ct);
        Assert.That((await journal.GetEvidenceAsync(company, connection.SourceCode, "CreateOrder", reference, Ct)).Status.Status,
            Is.EqualTo("Withdrawn"));
        Assert.ThrowsAsync<ErpIntegrationException>(async () => await journal.SubmitQueuedAsync(queued.Id, evidence,
            _ => throw new AssertionException("Withdrawn order must not submit"), Ct));
        Assert.ThrowsAsync<ErpIntegrationException>(async () => await journal.EnqueueAsync(connection, evidence, Ct));
    }

    [Test]
    public async Task Queued_order_with_changed_route_is_blocked_before_external_submission()
    {
        var (_, company) = await SeedAsync();
        await using var db = CreateContext();
        var connection = await db.Set<ErpConnection>().AsNoTracking().SingleAsync(x => x.CompanyCode == company, Ct);
        var route = new ErpOperationConfiguration
        {
            CompanyCode = company, ConnectionId = connection.Id, Operation = "Orders", Enabled = true
        };
        db.Set<ErpOperationConfiguration>().Add(route);
        await db.SaveChangesAsync(Ct);

        var order = new ErpOrderRequest(Guid.NewGuid(), "BM-43", new DateOnly(2024, 3, 20), 125,
            new[] { new ErpOrderLine(50, 12m) });
        var evidence = ErpSalesEvidencePolicy.Create(connection, "CreateOrder", order.ReferenceKey, order, order, 43, 1) with
        {
            Dispatch = new ErpQueuedOrderDispatch(order.OrderDate, connection.Id, connection.ConfigurationVersion, route.Revision)
        };
        var journal = new ErpSalesWriteJournal(db, _metadata);
        var queued = await journal.EnqueueAsync(connection, evidence, Ct);
        route.Revision = Guid.NewGuid();
        await db.SaveChangesAsync(Ct);

        var provider = new Mock<IErpSalesProvider>(MockBehavior.Strict);
        provider.SetupGet(x => x.SystemName).Returns(connection.Provider);
        var resolver = new ErpProviderResolver(new IErpProvider[] { provider.Object });
        // A changed route must fail before native order reconstruction or resolving a write provider.
        var queue = new ErpNativeOrderQueue(db, new ErpOperationRouter(db, resolver), resolver,
            new ErpOperationLock(db), null, journal);
        Assert.That(Assert.ThrowsAsync<ErpIntegrationException>(async () => await queue.DispatchAsync(queued.Id, Ct)).Code,
            Is.EqualTo("queued_order_configuration_changed"));
        var result = await journal.GetEvidenceAsync(company, connection.SourceCode, "CreateOrder", order.ReferenceKey, Ct);
        Assert.That(result.Status.Status, Is.EqualTo("BlockedBeforeSubmit"));
        Assert.That(result.Evidence.Documents, Is.Empty);
        await queue.DispatchAsync(queued.Id, Ct);
        Assert.That((await journal.GetEvidenceAsync(company, connection.SourceCode, "CreateOrder", order.ReferenceKey, Ct)).Status.Status,
            Is.EqualTo("BlockedBeforeSubmit"));
    }

    [Test]
    public async Task Payment_inbox_reservation_rolls_back_with_outer_transaction_and_replay_is_idempotent()
    {
        var (_, company) = await SeedAsync();
        await using var db = CreateContext();
        var connection = await db.Set<ErpConnection>().AsNoTracking().SingleAsync(x => x.CompanyCode == company, Ct);
        var order = new ErpOrderRequest(Guid.NewGuid(), "BM-43", new DateOnly(2024, 3, 20), 125,
            new[] { new ErpOrderLine(50, 12m) });
        var evidence = ErpSalesEvidencePolicy.Create(connection, "CreateOrder", order.ReferenceKey, order, order, 43, 1) with
        {
            Dispatch = new(order.OrderDate, connection.Id, connection.ConfigurationVersion, Guid.NewGuid()),
            Payment = new(Guid.NewGuid(), order.ReferenceKey, Guid.NewGuid(), 120000, order.OrderDate, new string('A', 64))
        };
        var journal = new ErpSalesWriteJournal(db, _metadata);
        await using (var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, Ct))
        {
            await journal.ReserveInTransactionAsync(connection, evidence, "Queued", true, Ct);
            await tx.RollbackAsync(Ct);
        }
        db.ChangeTracker.Clear();
        Assert.That(await db.Set<ErpSyncRun>().AnyAsync(x => x.CorrelationId == order.ReferenceKey, Ct), Is.False);

        await using (var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, Ct))
        {
            var first = await journal.ReserveInTransactionAsync(connection, evidence, "Queued", true, Ct);
            var duplicate = await journal.ReserveInTransactionAsync(connection, evidence, "Queued", true, Ct);
            Assert.That(duplicate.Id, Is.EqualTo(first.Id));
            Assert.ThrowsAsync<ErpIntegrationException>(async () =>
                await journal.ReserveInTransactionAsync(connection, evidence with { RequestFingerprint = new string('B', 64) }, "Queued", true, Ct));
            await tx.CommitAsync(Ct);
        }
        Assert.That(await db.Set<ErpSyncRun>().CountAsync(x => x.CorrelationId == order.ReferenceKey, Ct), Is.EqualTo(1));
    }

    [Test]
    public async Task Receipt_intent_binds_invoice_before_post_and_readback_never_resubmits()
    {
        var (_, company) = await SeedAsync();
        await using var db = CreateContext();
        var connection = await db.Set<ErpConnection>().AsNoTracking().SingleAsync(x => x.CompanyCode == company, Ct);
        var payment = new ErpAppliedPaymentEvidence(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 120000,
            new DateOnly(2024, 3, 20), new string('A', 64));
        var evidence = ErpSalesEvidencePolicy.Create(connection, "CreateReceipt", payment.PaymentId, payment, null, 42, 1) with
        {
            Payment = payment, Dispatch = new(payment.BusinessDate, connection.Id, connection.ConfigurationVersion, Guid.NewGuid()),
            ExternalCustomerId = 23
        };
        var journal = new ErpSalesWriteJournal(db, _metadata);
        int runId;
        await using (var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, Ct))
        {
            var run = await journal.ReserveInTransactionAsync(connection, evidence, "AwaitingInvoice", true, Ct);
            runId = run.Id;
            await tx.CommitAsync(Ct);
        }
        var plan = new ErpReceiptDispatchEvidence(201, 202, 1, 12000m, "IRT", "BM-P-42");
        int calls = 0;
        await journal.SubmitReceiptAsync(runId, evidence, plan, async token =>
        {
            calls++;
            await using var observer = CreateContext();
            var pending = await new ErpSalesWriteJournal(observer, _metadata).GetEvidenceAsync(company, connection.SourceCode, "CreateReceipt", payment.PaymentId, token);
            Assert.That(pending.Status.Status, Is.EqualTo("Pending"));
            Assert.That(pending.Evidence.Receipt, Is.EqualTo(plan));
            return new(true, new[] { new ErpSalesWriteDocument(301, "401", "Receipt") }, null);
        }, Ct);
        var reported = await journal.GetEvidenceAsync(company, connection.SourceCode, "CreateReceipt", payment.PaymentId, Ct);
        Assert.That(reported.Status.Status, Is.EqualTo("ReceiptReported"));
        await journal.SaveReceiptVerifiedAsync(runId, reported.Evidence, Ct);
        var verified = await journal.GetEvidenceAsync(company, connection.SourceCode, "CreateReceipt", payment.PaymentId, Ct);
        Assert.That(verified.Status.Status, Is.EqualTo("Reconciled"));
        Assert.That(verified.Evidence.Receipt, Is.EqualTo(plan));
        Assert.ThrowsAsync<ErpIntegrationException>(async () => await journal.SubmitReceiptAsync(runId, evidence, plan,
            _ => throw new AssertionException("Receipt must never be resubmitted"), Ct));
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public async Task Order_and_receipt_intent_rollback_together_and_uncertain_receipt_cannot_be_replayed()
    {
        var (_, company) = await SeedAsync();
        await using var db = CreateContext();
        var connection = await db.Set<ErpConnection>().AsNoTracking().SingleAsync(x => x.CompanyCode == company, Ct);
        var order = new ErpOrderRequest(Guid.NewGuid(), "BM-42", new DateOnly(2024, 3, 20), 125,
            new[] { new ErpOrderLine(50, 12m) });
        var payment = new ErpAppliedPaymentEvidence(Guid.NewGuid(), order.ReferenceKey, Guid.NewGuid(), 120000,
            order.OrderDate, new string('A', 64));
        var orderEvidence = ErpSalesEvidencePolicy.Create(connection, "CreateOrder", order.ReferenceKey, order, order, 42, 1) with
        {
            Payment = payment, Dispatch = new(order.OrderDate, connection.Id, connection.ConfigurationVersion, Guid.NewGuid())
        };
        var receiptEvidence = orderEvidence with { Operation = "CreateReceipt", CorrelationId = payment.PaymentId };
        var journal = new ErpSalesWriteJournal(db, _metadata);
        await using (var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, Ct))
        {
            await journal.ReserveInTransactionAsync(connection, orderEvidence, "Queued", true, Ct);
            await journal.ReserveInTransactionAsync(connection, receiptEvidence, "AwaitingInvoice", true, Ct);
            await tx.RollbackAsync(Ct);
        }
        db.ChangeTracker.Clear();
        Assert.That(await db.Set<ErpSyncRun>().AnyAsync(x => x.CorrelationId == order.ReferenceKey || x.CorrelationId == payment.PaymentId, Ct), Is.False);
        int runId;
        await using (var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, Ct))
        {
            await journal.ReserveInTransactionAsync(connection, orderEvidence, "Queued", true, Ct);
            runId = (await journal.ReserveInTransactionAsync(connection, receiptEvidence, "AwaitingInvoice", true, Ct)).Id;
            await tx.CommitAsync(Ct);
        }
        var plan = new ErpReceiptDispatchEvidence(201, 202, 1, 12000m, "IRT", "BM-P-42");
        int calls = 0;
        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () => await journal.SubmitReceiptAsync(runId, receiptEvidence, plan,
            _ => { calls++; throw new ErpIntegrationException("timeout"); }, Ct));
        Assert.That(error.Code, Is.EqualTo("erp_write_outcome_unknown"));
        Assert.That((await journal.GetEvidenceAsync(company, connection.SourceCode, "CreateReceipt", payment.PaymentId, Ct)).Status.Status,
            Is.EqualTo("ReviewRequired"));
        Assert.ThrowsAsync<ErpIntegrationException>(async () => await journal.SubmitReceiptAsync(runId, receiptEvidence, plan,
            _ => throw new AssertionException("Unknown receipt cannot be replayed"), Ct));
        Assert.That(calls, Is.EqualTo(1));
    }

    [TestCase("PublicPriceSync", false, false)]
    [TestCase("PublicPriceSync", true, false)]
    [TestCase("DraftStockSync", false, false)]
    [TestCase("DraftStockSync", true, false)]
    [TestCase("LiveStockSync", false, false)]
    [TestCase("LiveStockSync", true, false)]
    public async Task Disabled_or_unscheduled_application_route_never_fetches_or_writes(string operation,
        bool enabled, bool scheduled)
    {
        var (_, company) = await SeedAsync();
        await using var db = CreateContext();
        var connection = await db.Set<ErpConnection>().AsNoTracking()
            .SingleAsync(x => x.CompanyCode == company, Ct);
        db.Set<ErpOperationConfiguration>().Add(new ErpOperationConfiguration
        {
            CompanyCode = company, ConnectionId = connection.Id, Operation = operation,
            Enabled = enabled, ScheduleEnabled = scheduled
        });
        await db.SaveChangesAsync(Ct);

        // The provider may retain opt-in settings from an earlier configuration;
        // the administrator's effective route switch still takes precedence.
        var provider = new Mock<IErpCatalogApplicationProvider>(MockBehavior.Strict);
        provider.SetupGet(x => x.SystemName).Returns(connection.Provider);
        provider.Setup(x => x.GetApplicationSettings(It.IsAny<ErpConnection>()))
            .Returns(new ErpCatalogApplicationSettings
            {
                EnablePublicPriceSync = true, EnableDraftStockSync = true, EnableLiveStockSync = true,
                StockInSmallestUnitVerified = true, NativeSmallestUnitId = 1,
                ErpSmallestUnitName = "unit", StockWarehouseId = 0
            });
        var resolver = new ErpProviderResolver(new IErpProvider[] { provider.Object });
        var application = new ErpCatalogApplicationService(db, resolver, null, null);

        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await application.RunPageAsync(connection, operation, 0, 100, Ct));
        Assert.That(error.Code, Is.EqualTo("catalog_application_disabled"));
        provider.Verify(x => x.GetProductsAsync(It.IsAny<ErpConnection>(), It.IsAny<int>(),
            It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        provider.Verify(x => x.GetStockForProductsAsync(It.IsAny<ErpConnection>(),
            It.IsAny<IReadOnlyList<string>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(await db.Set<ErpSyncRun>().AnyAsync(x =>
            x.ConnectionId == connection.Id && x.Operation == operation, Ct), Is.False);
    }

    [Test]
    public async Task Contract_price_snapshots_are_customer_and_store_scoped_and_disabled_route_ignores_saved_rates()
    {
        var (customerId, company) = await SeedAsync();
        var (secondCustomerId, _) = await SeedAsync();
        await using var db = CreateContext();
        var connection = await db.Set<ErpConnection>().AsNoTracking().SingleAsync(x => x.CompanyCode == company, Ct);
        var now = DateTime.UtcNow;
        var unit = new BonakMarket.Core.Common.QuantityUnit { Name = "unit-" + company, NamePlural = "units" };
        var template = new BonakMarket.Core.Catalog.Products.ProductTemplate { Name = "test", ViewPath = "Product" };
        db.Add(unit);
        db.Add(template);
        await db.SaveChangesAsync(Ct);
        var product = new BonakMarket.Core.Catalog.Products.Product
        {
            Name = "Contract product", Sku = company,
            ProductTemplateId = template.Id, QuantityUnitId = unit.Id,
            ProductType = BonakMarket.Core.Catalog.Products.ProductType.SimpleProduct,
            Published = true, Price = 1500m, CreatedOnUtc = now, UpdatedOnUtc = now,
            OrderMinimumQuantity = 1, OrderMaximumQuantity = 50, QuantityStep = 1
        };
        db.Products.Add(product);
        await db.SaveChangesAsync(Ct);
        var catalog = new ErpProduct("125", company, product.Name, true, true, null, null, null, null,
            null, "unit", "pack", 12m, null, null, 1500m, null, null, null, null);
        var mapping = new ErpCatalogProduct
        {
            CompanyCode = company, SourceCode = connection.SourceCode, ConnectionId = connection.Id,
            ProductId = product.Id, ExternalId = "125", Name = product.Name, Sku = product.Sku,
            ActiveForSale = true, LastSeenUtc = now, SnapshotJson = System.Text.Json.JsonSerializer.Serialize(catalog)
        };
        var route = new ErpOperationConfiguration
        {
            CompanyCode = company, ConnectionId = connection.Id, Operation = ErpContractPriceSync.Operation,
            Enabled = true, ScheduleEnabled = true, BatchSize = 5
        };
        db.Add(mapping);
        db.Add(route);
        db.AddRange(new[] { customerId, secondCustomerId }.Select((id, i) => new ErpCustomerMapping
        {
            CustomerId = id, CompanyCode = company, SourceCode = connection.SourceCode,
            ErpCustomerId = (12 + i).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ReferenceCode = Guid.NewGuid().ToString("N"), Status = ErpCustomerSyncStatus.Linked,
            CreatedOnUtc = now, UpdatedOnUtc = now
        }));
        await db.SaveChangesAsync(Ct);

        var policy = new ErpContractPricingSettings
        {
            Enabled = true, StoreId = 1, SemanticsVerified = true, NativeFallbackApproved = true,
            IncludesTax = false, DateCalendar = "Gregorian", BusinessTimeZone = "UTC"
        };
        var units = new ErpCatalogApplicationSettings { NativeSmallestUnitId = unit.Id, ErpSmallestUnitName = "unit" };
        var provider = new Mock<IErpContractPriceProvider>(MockBehavior.Strict);
        provider.SetupGet(x => x.SystemName).Returns(connection.Provider);
        provider.Setup(x => x.GetContractPricingSettings(It.IsAny<ErpConnection>())).Returns(policy);
        provider.Setup(x => x.GetApplicationSettings(It.IsAny<ErpConnection>())).Returns(units);
        var today = DateOnly.FromDateTime(now);
        ErpPrice Rate(string id, string customer, decimal amount) => new(
            ExternalId: id, ProductExternalId: "125", SalePrice: amount, ConsumerPrice: null, ManufacturerPrice: null,
            StartDate: today.AddDays(-1).ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture),
            EndDate: today.AddDays(1).ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture),
            DistributionId: null, CustomerId: customer, CustomerCategoryId: null, CustomerActivityId: null,
            CustomerLevelId: null, PaymentTypeId: null, PaymentUsanceId: null, OrderTypeId: null, StateId: null,
            CountyId: null, AreaId: null, MainCustomerTypeId: null, SubCustomerTypeId: null, RateCode: null)
        { SourcePriceCurrencyCode = "IRR", RialPrices = new ErpRialPrices(amount, null, null) };

        provider.Setup(x => x.GetProductPricesAsync(It.IsAny<ErpConnection>(), "125", It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<ErpPrice>)new[] { Rate("1", "12", 1000m), Rate("2", "13", 800m) });
        var resolver = new ErpProviderResolver(new IErpProvider[] { provider.Object });
        var sync = new ErpContractPriceSync(db, resolver, _metadata);
        Assert.That(await sync.RunPageAsync(connection, route, Ct), Is.EqualTo(1));
        var reader = new ErpContractPriceReader(db, resolver, _metadata);
        Assert.That(await reader.GetAmountAsync(product, customerId, 1, false, new[] { product.Id }, Ct), Is.EqualTo(1000m));
        Assert.That(await reader.GetAmountAsync(product, secondCustomerId, 1, false, new[] { product.Id }, Ct), Is.EqualTo(800m));
        Assert.That(await reader.GetAmountAsync(product, customerId, 2, false, new[] { product.Id }, Ct), Is.Null);
        Assert.That(await reader.GetAmountAsync(product, customerId, 1, true, new[] { product.Id }, Ct), Is.Null);
        Assert.That(await db.Products.AsNoTracking().Where(x => x.Id == product.Id).Select(x => x.Price).SingleAsync(Ct), Is.EqualTo(1500m));

        // Complete empty feed replaces the earlier snapshot, not a merge that leaves obsolete rates.
        provider.Setup(x => x.GetProductPricesAsync(It.IsAny<ErpConnection>(), "125", It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<ErpPrice>)Array.Empty<ErpPrice>());
        Assert.That(await sync.RunPageAsync(connection, route, Ct), Is.EqualTo(1));
        Assert.That(await new ErpContractPriceReader(db, resolver, _metadata).GetAmountAsync(product, customerId, 1, false, new[] { product.Id }, Ct), Is.Null);

        // A disabled route takes effect even with the connection provider flag still enabled.
        route.Enabled = false;
        route.ScheduleEnabled = false;
        route.Revision = Guid.NewGuid();
        await db.SaveChangesAsync(Ct);
        Assert.That(await new ErpContractPriceReader(db, resolver, _metadata).GetAmountAsync(product, customerId, 1, false, new[] { product.Id }, Ct), Is.Null);
        Assert.ThrowsAsync<ErpIntegrationException>(async () => await sync.RunPageAsync(connection, route, Ct));
        provider.Verify(x => x.GetProductPricesAsync(It.IsAny<ErpConnection>(), "125", It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Test]
    public async Task Generic_attribute_tampering_cannot_authorize_queued_sales_submission()
    {
        var (_, company) = await SeedAsync();
        await using var db = CreateContext();
        var connection = await db.Set<ErpConnection>().AsNoTracking().SingleAsync(x => x.CompanyCode == company, Ct);
        var order = new ErpOrderRequest(Guid.NewGuid(), "BM-42", new DateOnly(2024, 3, 20), 125,
            new[] { new ErpOrderLine(50, 12m) });
        var evidence = ErpSalesEvidencePolicy.Create(connection, "CreateOrder", order.ReferenceKey, order, order, 42, 1) with
        {
            Dispatch = new(order.OrderDate, connection.Id, connection.ConfigurationVersion, Guid.NewGuid())
        };
        var journal = new ErpSalesWriteJournal(db, _metadata);
        var queued = await journal.EnqueueAsync(connection, evidence, Ct);
        var attr = await db.GenericAttributes.SingleAsync(x => x.KeyGroup == nameof(ErpSyncRun) && x.EntityId == queued.Id, Ct);
        Assert.That(attr.Value, Does.Not.Contain("RequestFingerprint"));
        attr.Value = System.Text.Json.JsonSerializer.Serialize(evidence);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        var calls = 0;
        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await journal.SubmitQueuedAsync(queued.Id, evidence, _ =>
            {
                calls++;
                throw new AssertionException("Tampered evidence must not authorize submission.");
            }, Ct));
        Assert.That(error.Code, Is.EqualTo("invalid_sales_evidence"));
        Assert.That(calls, Is.Zero);
        Assert.That((await journal.GetStatusAsync(company, "CreateOrder", order.ReferenceKey, Ct)).Status, Is.EqualTo("Queued"));
        Assert.ThrowsAsync<ErpIntegrationException>(async () => await journal.EnqueueAsync(connection, evidence, Ct));
    }

}
