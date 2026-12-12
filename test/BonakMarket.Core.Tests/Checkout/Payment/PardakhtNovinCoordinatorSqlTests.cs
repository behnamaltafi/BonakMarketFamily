using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentMigrator.Infrastructure;
using FluentMigrator.Runner;
using FluentMigrator.Runner.Conventions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Moq;
using NUnit.Framework;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Common;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Stores;
using BonakMarket.Data;
using BonakMarket.Data.Providers;
using BonakMarket.Engine;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Contracts;
using BonakMarket.PaymentGateway.Services;
using BonakMarket.PaymentGateway.Models;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;
using BonakMarket.Messaging.Services;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.Core.Tests.Checkout.Payment;

/// <summary>Local-only fresh and migrated SQL Server verification with fake bank responses.</summary>
[TestFixture(false)]
[TestFixture(true)]
[Category("Payment.SqlServer")]
[NonParallelizable]
public sealed class PardakhtNovinCoordinatorSqlTests(bool migrated) : ServiceTestBase
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private const string Pin = "synthetic-pna-pin";
    private readonly IDataProtectionProvider _protection = new EphemeralDataProtectionProvider();
    private DataSettings _previousSettings;
    private string _database;
    private string _masterConnection;
    private string _connection;
    private bool _ownsDatabase;
    private int _storeId;

    // Isolate each scenario: immutable merchant history intentionally prevents credential
    // changes and repeated configuration across parameterized tests.
    [SetUp]
    public async Task SetUpDatabaseAsync()
    {
        var connection = Environment.GetEnvironmentVariable("BONAK_PAYMENT_TEST_SQLSERVER");
        if (string.IsNullOrWhiteSpace(connection))
        {
            Assert.Ignore("Set BONAK_PAYMENT_TEST_SQLSERVER to an isolated local SQL Server connection string.");
        }

        var builder = new SqlConnectionStringBuilder(connection);
        var host = builder.DataSource.ToLowerInvariant();
        if (host.StartsWith("tcp:", StringComparison.Ordinal))
        {
            host = host[4..];
        }

        host = host.Split(',', '\\')[0];
        if (host is not ("localhost" or "127.0.0.1" or "." or "(local)" or "(localdb)"))
        {
            Assert.Fail("Payment integration tests accept local SQL Server only.");
        }

        _database = "BonakPaymentTest_" + Guid.NewGuid().ToString("N");
        builder.InitialCatalog = "master";
        builder.AttachDBFilename = string.Empty;
        builder.Pooling = false;
        builder.Enlist = false;
        builder.MultipleActiveResultSets = false;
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
                TenantName = "PaymentTest",
                DbFactory = factory
            };
            await using (var db = CreateContext(!migrated))
            {
                Assert.That(await db.Database.EnsureCreatedAsync(Ct), Is.True);
            }

            if (migrated)
            {
                ApplyPaymentMigration();
            }

            await using var seed = CreateContext();
            var now = DateTime.UtcNow;
            var currency = new Currency { Name = "Rial", CurrencyCode = "IRR", Rate = 1m,
                Published = true, CreatedOnUtc = now, UpdatedOnUtc = now };
            seed.Currencies.Add(currency);
            await seed.SaveChangesAsync(Ct);
            var store = new Store { Name = "Test store", Url = "https://store.example.test/",
                SslEnabled = true, DefaultCurrencyId = currency.Id, PrimaryExchangeRateCurrencyId = currency.Id };
            seed.Set<Store>().Add(store);
            await seed.SaveChangesAsync(Ct);
            _storeId = store.Id;

            var configuration = new PardakhtNovinConfigurationService(seed, _protection);
            var result = await configuration.CredentialStore.SaveAsync(_storeId, Guid.Empty, Pin, Ct);
            Assert.That(result, Is.EqualTo(MerchantConfigurationStatus.Saved));
        }
        catch
        {
            await DropDatabaseAsync();
            throw;
        }
    }

    [TearDown]
    public async Task DropDatabaseAsync()
    {
        try
        {
            if (_ownsDatabase)
            {
                if (!_database.StartsWith("BonakPaymentTest_", StringComparison.Ordinal))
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
    public async Task Committed_claim_precedes_network_and_repeat_does_not_send()
    {
        var snapshot = await SeedOrderAsync();
        await using var db = CreateContext();
        using var handler = new FakeBank(async cancellationToken =>
        {
            Assert.That(db.Database.CurrentTransaction, Is.Null);
            var row = await ReadAttemptAsync(snapshot.OrderId);
            Assert.That(row.Status, Is.EqualTo(PaymentAttemptStatus.Initiating));
            Assert.That(row.HoldsOrderReservation, Is.True);
            return TokenResponse();
        });
        using var http = new HttpClient(handler);
        var service = Coordinator(db, http);

        var result = await service.StartAsync(snapshot, Ct);
        Assert.That(result.Outcome, Is.EqualTo(OnlinePaymentStartOutcome.AwaitingPayment));
        Assert.That(result.Handoff?.Url, Is.Not.Null);
        var persisted = await ReadAttemptAsync(snapshot.OrderId);
        Assert.That(persisted.PublicId, Is.EqualTo(result.PaymentId));
        Assert.That(persisted.Status, Is.EqualTo(PaymentAttemptStatus.AwaitingPayment));
        Assert.That(persisted.Authority, Is.EqualTo("token-" + snapshot.OrderId));
        Assert.That(persisted.ApplicationStatus, Is.EqualTo(PaymentApplicationStatus.NotApplied));

        var retry = await service.StartAsync(snapshot, Ct);
        Assert.That(retry.Outcome, Is.EqualTo(OnlinePaymentStartOutcome.ExistingAttempt));
        Assert.That(retry.PaymentId, Is.EqualTo(result.PaymentId));
        Assert.That(retry.Handoff?.Url, Is.Null);
        Assert.That(handler.Calls, Is.EqualTo(1));
        await AssertNativePendingAsync(snapshot.OrderId);

        HttpResponseMessage TokenResponse() => Reply($$"""{"status":0,"token":"token-{{snapshot.OrderId}}"}""");
    }

    [Test]
    public async Task Unknown_response_holds_order_and_blocks_all_resubmission()
    {
        var snapshot = await SeedOrderAsync();
        await using var db = CreateContext();
        using var handler = new FakeBank(_ => Task.FromResult(Reply("{}", HttpStatusCode.ServiceUnavailable)));
        using var http = new HttpClient(handler);
        var service = Coordinator(db, http);

        var result = await service.StartAsync(snapshot, Ct);
        Assert.That(result.Outcome, Is.EqualTo(OnlinePaymentStartOutcome.RequiresReconciliation));
        Assert.That(result.Handoff?.Url, Is.Null);
        var row = await ReadAttemptAsync(snapshot.OrderId);
        Assert.That(row.Status, Is.EqualTo(PaymentAttemptStatus.Unknown));
        Assert.That(row.HoldsOrderReservation, Is.True);
        Assert.That(row.Authority, Is.Null);

        var repeated = await service.StartAsync(snapshot, Ct);
        var other = await service.StartAsync(snapshot with { IdempotencyKey = Guid.NewGuid() }, Ct);
        Assert.That(repeated.Outcome, Is.EqualTo(OnlinePaymentStartOutcome.RequiresReconciliation));
        Assert.That(other.Outcome, Is.EqualTo(OnlinePaymentStartOutcome.ReservationConflict));
        Assert.That(handler.Calls, Is.EqualTo(1));
        await AssertNativePendingAsync(snapshot.OrderId);
    }

    [Test]
    public async Task Concurrent_context_cannot_submit_same_or_different_key_while_first_is_in_bank()
    {
        var snapshot = await SeedOrderAsync();
        await using var firstDb = CreateContext();
        await using var secondDb = CreateContext();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new FakeBank(async cancellationToken =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            return Reply($$"""{"status":0,"token":"token-{{snapshot.OrderId}}"}""");
        });
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        var first = Coordinator(firstDb, http).StartAsync(snapshot, Ct);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var service = Coordinator(secondDb, http);
            var repeated = await service.StartAsync(snapshot, Ct);
            var other = await service.StartAsync(snapshot with { IdempotencyKey = Guid.NewGuid() }, Ct);
            Assert.That(repeated.Outcome, Is.EqualTo(OnlinePaymentStartOutcome.RequiresReconciliation));
            Assert.That(other.Outcome, Is.EqualTo(OnlinePaymentStartOutcome.ReservationConflict));
        }
        finally
        {
            release.TrySetResult();
            await first;
        }

        Assert.That(handler.Calls, Is.EqualTo(1));
        Assert.That((await ReadAttemptAsync(snapshot.OrderId)).Status, Is.EqualTo(PaymentAttemptStatus.AwaitingPayment));
    }

    [Test]
    public async Task Wrong_owner_store_amount_and_native_method_do_not_create_attempt()
    {
        var snapshot = await SeedOrderAsync();
        await using var db = CreateContext();
        using var handler = new FakeBank(_ => Task.FromResult(Reply("{}")));
        using var http = new HttpClient(handler);
        var service = Coordinator(db, http);

        foreach (var wrong in new[] { snapshot with { CustomerId = int.MaxValue },
            snapshot with { StoreId = int.MaxValue }, snapshot with { Amount = 999m } })
        {
            Assert.That((await service.StartAsync(wrong, Ct)).Outcome, Is.EqualTo(OnlinePaymentStartOutcome.OrderNotPayable));
        }

        await db.Set<Order>().Where(x => x.Id == snapshot.OrderId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.PaymentMethodSystemName, "Payments.Prepayment"), Ct);
        Assert.That((await service.StartAsync(snapshot, Ct)).Outcome, Is.EqualTo(OnlinePaymentStartOutcome.OrderNotPayable));
        Assert.That(await db.Set<PaymentAttempt>().AnyAsync(x => x.OrderId == snapshot.OrderId, Ct), Is.False);
        Assert.That(handler.Calls, Is.Zero);
    }

    [Test]
    public async Task Changed_order_during_bank_call_preserves_authority_but_never_returns_redirect()
    {
        var snapshot = await SeedOrderAsync();
        await using var db = CreateContext();
        using var handler = new FakeBank(async cancellationToken =>
        {
            await using var edit = CreateContext();
            await edit.Set<Order>().Where(x => x.Id == snapshot.OrderId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.OrderTotal, 2000m), cancellationToken);
            return Reply($$"""{"status":0,"token":"token-{{snapshot.OrderId}}"}""");
        });
        using var http = new HttpClient(handler);
        var result = await Coordinator(db, http).StartAsync(snapshot, Ct);
        Assert.That(result.Outcome, Is.EqualTo(OnlinePaymentStartOutcome.RequiresReconciliation));
        Assert.That(result.Handoff?.Url, Is.Null);
        var row = await ReadAttemptAsync(snapshot.OrderId);
        Assert.That(row.Authority, Is.Not.Null);
        Assert.That(row.Status, Is.EqualTo(PaymentAttemptStatus.Unknown));
        Assert.That(row.HoldsOrderReservation, Is.True);
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    [Test]
    public async Task Database_unique_reservation_blocks_direct_duplicate()
    {
        var snapshot = await SeedOrderAsync();
        await using var db = CreateContext();
        var config = await new PardakhtNovinConfigurationService(db, _protection).CredentialStore.ReadAsync(_storeId, Ct);
        PaymentAttempt Attempt() => new(snapshot.OrderId, _storeId, PardakhtNovinProvider.SystemName,
            config.AccountId, config.ConfigurationId, Guid.NewGuid(), snapshot.Amount,
            "IRR", PaymentAmountUnit.Rial, DateTime.UtcNow);

        db.Set<PaymentAttempt>().Add(Attempt());
        await db.SaveChangesAsync(Ct);
        db.Set<PaymentAttempt>().Add(Attempt());
        Assert.ThrowsAsync<DbUpdateException>(async () => await db.SaveChangesAsync(Ct));
    }

    [Test]
    public async Task Active_database_transaction_is_rejected_before_any_bank_request()
    {
        var snapshot = await SeedOrderAsync();
        await using var db = CreateContext();
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        using var handler = new FakeBank(_ => Task.FromResult(Reply("{}")));
        using var http = new HttpClient(handler);
        Assert.ThrowsAsync<InvalidOperationException>(async () => await Coordinator(db, http).StartAsync(snapshot, Ct));
        Assert.That(handler.Calls, Is.Zero);
    }

    [Test]
    public async Task Valid_callback_without_amount_records_observation_and_never_marks_native_paid()
    {
        var snapshot = await SeedOrderAsync();
        var attempt = await SeedAwaitingAttemptAsync(snapshot);
        await using var db = CreateContext();
        using var handler = new FakeBank(async cancellationToken =>
        {
            Assert.That(db.Database.CurrentTransaction, Is.Null);
            var row = await ReadAttemptAsync(snapshot.OrderId);
            Assert.That(row.Status, Is.EqualTo(PaymentAttemptStatus.Verifying));
            Assert.That(row.ConfirmationStartedOnUtc, Is.Not.Null);
            return Reply(JsonSerializer.Serialize(new { status = 0, token = attempt.Authority, rrn = "123456789012" }));
        });
        using var http = new HttpClient(handler);
        var coordinator = Coordinator(db, http);

        var outcome = await coordinator.ConfirmCallbackAsync(_storeId, attempt.PublicId, attempt.Authority, Ct);
        Assert.That(outcome, Is.EqualTo(OnlinePaymentCallbackOutcome.ConfirmationObserved));
        var row = await ReadAttemptAsync(snapshot.OrderId);
        Assert.That(row.Status, Is.EqualTo(PaymentAttemptStatus.Unknown));
        Assert.That(row.ConfirmationReferenceId, Is.EqualTo("123456789012"));
        Assert.That(row.ConfirmationReportedAmount, Is.Null);
        Assert.That(row.ReferenceId, Is.Null);
        Assert.That(row.VerifiedOnUtc, Is.Null);
        Assert.That(row.HoldsOrderReservation, Is.True);
        Assert.That(row.ApplicationStatus, Is.EqualTo(PaymentApplicationStatus.NotApplied));

        Assert.That(await coordinator.ConfirmCallbackAsync(_storeId, attempt.PublicId, attempt.Authority, Ct),
            Is.EqualTo(OnlinePaymentCallbackOutcome.ConfirmationObserved));
        Assert.That(handler.Calls, Is.EqualTo(1));
        await AssertNativePendingAsync(snapshot.OrderId);
    }

    [Test]
    public async Task Invalid_callback_cannot_initiate_bank_confirmation()
    {
        var snapshot = await SeedOrderAsync();
        var attempt = await SeedAwaitingAttemptAsync(snapshot);
        await using var db = CreateContext();
        using var handler = new FakeBank(_ => Task.FromResult(Reply("{}")));
        using var http = new HttpClient(handler);
        var coordinator = Coordinator(db, http);

        Assert.That(await coordinator.ConfirmCallbackAsync(_storeId, attempt.PublicId, "wrong-token", Ct),
            Is.EqualTo(OnlinePaymentCallbackOutcome.InvalidCorrelation));
        Assert.That(await coordinator.ConfirmCallbackAsync(int.MaxValue, attempt.PublicId, attempt.Authority, Ct),
            Is.EqualTo(OnlinePaymentCallbackOutcome.InvalidCorrelation));
        Assert.That(await coordinator.ConfirmCallbackAsync(_storeId, Guid.NewGuid(), attempt.Authority, Ct),
            Is.EqualTo(OnlinePaymentCallbackOutcome.InvalidCorrelation));
        Assert.That(handler.Calls, Is.Zero);
        Assert.That((await ReadAttemptAsync(snapshot.OrderId)).Status, Is.EqualTo(PaymentAttemptStatus.AwaitingPayment));
    }

    [Test]
    public async Task Concurrent_and_failed_confirm_never_replay_bank_call()
    {
        var snapshot = await SeedOrderAsync();
        var attempt = await SeedAwaitingAttemptAsync(snapshot);
        await using var firstDb = CreateContext();
        await using var secondDb = CreateContext();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new FakeBank(async cancellationToken =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            return Reply("{}", HttpStatusCode.ServiceUnavailable);
        });
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        var first = Coordinator(firstDb, http).ConfirmCallbackAsync(_storeId, attempt.PublicId, attempt.Authority, Ct);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.That(await Coordinator(secondDb, http).ConfirmCallbackAsync(_storeId, attempt.PublicId, attempt.Authority, Ct),
                Is.EqualTo(OnlinePaymentCallbackOutcome.RequiresReconciliation));
        }
        finally
        {
            release.TrySetResult();
            Assert.That(await first, Is.EqualTo(OnlinePaymentCallbackOutcome.RequiresReconciliation));
        }

        Assert.That(await Coordinator(secondDb, http).ConfirmCallbackAsync(_storeId, attempt.PublicId, attempt.Authority, Ct),
            Is.EqualTo(OnlinePaymentCallbackOutcome.RequiresReconciliation));
        var row = await ReadAttemptAsync(snapshot.OrderId);
        Assert.That(row.ConfirmationObservedOnUtc, Is.Not.Null);
        Assert.That(row.Status, Is.EqualTo(PaymentAttemptStatus.Unknown));
        Assert.That(row.HoldsOrderReservation, Is.True);
        Assert.That(handler.Calls, Is.EqualTo(1));
        await AssertNativePendingAsync(snapshot.OrderId);
    }

    private async Task<PaymentAttempt> SeedAwaitingAttemptAsync(OnlinePaymentSnapshot snapshot)
    {
        await using var db = CreateContext();
        var config = await new PardakhtNovinConfigurationService(db, _protection).CredentialStore.ReadAsync(_storeId, Ct);
        var attempt = new PaymentAttempt(snapshot.OrderId, _storeId, PardakhtNovinProvider.SystemName,
            config.AccountId, config.ConfigurationId, snapshot.IdempotencyKey, snapshot.Amount,
            "IRR", PaymentAmountUnit.Rial, DateTime.UtcNow);
        attempt.BindOrderIdentity(snapshot.OrderGuid, snapshot.CustomerId, DateTime.UtcNow);
        attempt.BeginInitiation(DateTime.UtcNow);
        attempt.RecordAuthority("token-" + snapshot.OrderId, null, DateTime.UtcNow);
        db.Set<PaymentAttempt>().Add(attempt);
        await db.SaveChangesAsync(Ct);
        return attempt;
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    public async Task Callback_applies_only_persisted_verification_and_is_idempotent(bool verified, bool freshEvidence)
    {
        var snapshot = await SeedOrderAsync();
        var attempt = verified ? await SeedVerifiedAttemptAsync(snapshot) : await SeedAwaitingAttemptAsync(snapshot);
        var bankResponse = freshEvidence
            ? JsonSerializer.Serialize(new { status = 0, token = attempt.Authority, rrn = "123456789012", amount = 1000 })
            : JsonSerializer.Serialize(new { status = 0, token = attempt.Authority, rrn = "123456789012" });
        using var handler = new FakeBank(_ => Task.FromResult(Reply(bankResponse)));
        using var http = new HttpClient(handler);
        await using var db = CreateContext();
        var native = NativeSettlement(db);
        var lifecycle = new OnlinePaymentLifecycle(Coordinator(db, http), null, null);
        var worker = new OnlinePaymentEndpointWorker(db, null, lifecycle, Settlement(db, native));
        var provider = PardakhtNovinProvider.SystemName;
        var origin = OnlinePaymentPolicy.BuildCallbackUrl(new Uri("https://store.example.test/"), attempt.PublicId, provider);
        var fields = new[] { new KeyValuePair<string, StringValues>("Token", attempt.Authority) };
        bool shouldApply = verified || freshEvidence;
        var expected = shouldApply ? OnlinePaymentCallbackOutcome.AlreadyVerified : OnlinePaymentCallbackOutcome.ConfirmationObserved;

        Assert.That(await worker.ObserveAsync(provider, attempt.PublicId, origin, fields, Ct), Is.EqualTo(expected));
        Assert.That(await worker.ObserveAsync(provider, attempt.PublicId, origin, fields, Ct), Is.EqualTo(expected));
        Assert.That(handler.Calls, Is.EqualTo(verified ? 0 : 1));
        native.Verify(x => x.MarkOrderAsPaidAsync(It.IsAny<Order>()), shouldApply ? Times.Once() : Times.Never());

        var order = await db.Set<Order>().AsNoTracking().SingleAsync(x => x.Id == snapshot.OrderId, Ct);
        Assert.That(order.PaymentStatus, Is.EqualTo(shouldApply ? PaymentStatus.Paid : PaymentStatus.Pending));
        Assert.That(await db.Set<OutboxMessage>().AsNoTracking().CountAsync(x => x.MessageId == attempt.PublicId, Ct),
            Is.EqualTo(shouldApply ? 1 : 0));
    }

    [Test]
    public async Task Previously_confirmed_pna_without_fresh_finality_stays_provisional()
    {
        var snapshot = await SeedOrderAsync();
        var attempt = await SeedAwaitingAttemptAsync(snapshot);
        var response = JsonSerializer.Serialize(new { status = 2, token = attempt.Authority, rrn = "123456789012", amount = 1000 });
        using var handler = new FakeBank(_ => Task.FromResult(Reply(response)));
        using var http = new HttpClient(handler);
        await using var db = CreateContext();

        Assert.That(await Coordinator(db, http).ConfirmCallbackAsync(_storeId, attempt.PublicId, attempt.Authority, Ct),
            Is.EqualTo(OnlinePaymentCallbackOutcome.ConfirmationObserved));
        var row = await ReadAttemptAsync(snapshot.OrderId);
        Assert.That(row.Status, Is.EqualTo(PaymentAttemptStatus.Unknown));
        Assert.That(row.ReferenceId, Is.Null);
        Assert.That(row.HoldsOrderReservation, Is.True);
        await AssertNativePendingAsync(snapshot.OrderId);
    }

    [Test]
    public async Task Verified_settlement_uses_native_service_once_and_persists_reference()
    {
        var snapshot = await SeedOrderAsync();
        var attempt = await SeedVerifiedAttemptAsync(snapshot);
        await using var db = CreateContext();
        var native = NativeSettlement(db);
        var service = Settlement(db, native);
        Assert.That(await service.ApplyAsync(_storeId, attempt.PublicId, PardakhtNovinProvider.SystemName, Ct), Is.EqualTo(OnlinePaymentSettlementOutcome.Applied));
        Assert.That(await service.ApplyAsync(_storeId, attempt.PublicId, PardakhtNovinProvider.SystemName, Ct), Is.EqualTo(OnlinePaymentSettlementOutcome.AlreadyApplied));
        native.Verify(x => x.MarkOrderAsPaidAsync(It.IsAny<Order>()), Times.Once);

        var row = await ReadAttemptAsync(snapshot.OrderId);
        Assert.That(row.ApplicationStatus, Is.EqualTo(PaymentApplicationStatus.Applied));
        var order = await db.Set<Order>().AsNoTracking().SingleAsync(x => x.Id == snapshot.OrderId, Ct);
        Assert.That(order.PaymentStatus, Is.EqualTo(PaymentStatus.Paid));
        Assert.That(order.CaptureTransactionId, Is.EqualTo(attempt.ReferenceId));
        Assert.That(order.AuthorizationTransactionId, Is.EqualTo(attempt.Authority));

        var messages = await db.Set<OutboxMessage>().AsNoTracking()
            .Where(x => x.MessageId == attempt.PublicId).ToListAsync(Ct);
        Assert.That(messages.Count, Is.EqualTo(1));
        var message = messages.Single();
        Assert.That(message.Status, Is.EqualTo(OutboxStatus.Pending));
        Assert.That(message.MessageType, Is.EqualTo(PaymentAppliedMessage.MessageType));
        Assert.That(message.MessageVersion, Is.EqualTo(PaymentAppliedMessage.Version));
        Assert.That(message.Destination, Is.EqualTo(MessageDestinations.Local));
        Assert.That(message.StoreId, Is.EqualTo(_storeId));
        var payload = JsonSerializer.Deserialize<PaymentAppliedMessage>(message.Payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.That(payload, Is.EqualTo(new PaymentAppliedMessage(attempt.PublicId, snapshot.OrderId,
            snapshot.OrderGuid, _storeId, 1000, "IRR")));
    }

    [Test]
    public async Task Native_failure_after_save_rolls_back_order_and_attempt()
    {
        var snapshot = await SeedOrderAsync();
        var attempt = await SeedVerifiedAttemptAsync(snapshot);
        await using var db = CreateContext();
        var native = NativeSettlement(db, failAfterSave: true);
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await Settlement(db, native).ApplyAsync(_storeId, attempt.PublicId, PardakhtNovinProvider.SystemName, Ct));
        var row = await ReadAttemptAsync(snapshot.OrderId);
        Assert.That(row.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
        Assert.That(row.ApplicationStatus, Is.EqualTo(PaymentApplicationStatus.NotApplied));
        Assert.That(db.ChangeTracker.HasChanges(), Is.False);
        Assert.That(await db.Set<OutboxMessage>().AnyAsync(x => x.MessageId == attempt.PublicId, Ct), Is.False);
        await AssertNativePendingAsync(snapshot.OrderId);
    }

    [Test]
    public async Task Provisional_confirm_does_not_call_native_settlement()
    {
        var snapshot = await SeedOrderAsync();
        var attempt = await SeedAwaitingAttemptAsync(snapshot);
        await using var db = CreateContext();
        var row = await db.Set<PaymentAttempt>().SingleAsync(x => x.Id == attempt.Id, Ct);
        row.BeginVerification(DateTime.UtcNow);
        row.RecordConfirmationObservation(0, "1234", 1000, true, DateTime.UtcNow);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var native = NativeSettlement(db);
        Assert.That(await Settlement(db, native).ApplyAsync(_storeId, attempt.PublicId, PardakhtNovinProvider.SystemName, Ct),
            Is.EqualTo(OnlinePaymentSettlementOutcome.NotVerified));
        native.Verify(x => x.MarkOrderAsPaidAsync(It.IsAny<Order>()), Times.Never);
        Assert.That(await db.Set<OutboxMessage>().AnyAsync(x => x.MessageId == attempt.PublicId, Ct), Is.False);
        await AssertNativePendingAsync(snapshot.OrderId);
    }

    [TestCase("amount")]
    [TestCase("cancelled")]
    [TestCase("already-paid")]
    [TestCase("order-guid")]
    [TestCase("currency")]
    public async Task Verified_payment_with_native_conflict_is_retained_for_review(string conflict)
    {
        var snapshot = await SeedOrderAsync();
        var attempt = await SeedVerifiedAttemptAsync(snapshot);
        await using var db = CreateContext();
        var order = await db.Set<Order>().SingleAsync(x => x.Id == snapshot.OrderId, Ct);
        switch (conflict)
        {
            case "amount": order.OrderTotal = 2000m; break;
            case "cancelled": order.OrderStatus = OrderStatus.Cancelled; break;
            case "already-paid": order.PaymentStatus = PaymentStatus.Paid; order.PaidDateUtc = DateTime.UtcNow; break;
            case "order-guid": order.OrderGuid = Guid.NewGuid(); break;
        }
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var native = NativeSettlement(db);
        Assert.That(await Settlement(db, native, conflict == "currency" ? "IRT" : "IRR")
            .ApplyAsync(_storeId, attempt.PublicId, PardakhtNovinProvider.SystemName, Ct), Is.EqualTo(OnlinePaymentSettlementOutcome.RequiresReview));
        native.Verify(x => x.MarkOrderAsPaidAsync(It.IsAny<Order>()), Times.Never);
        var row = await ReadAttemptAsync(snapshot.OrderId);
        Assert.That(row.ApplicationStatus, Is.EqualTo(PaymentApplicationStatus.RequiresReview));
        Assert.That(row.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
        Assert.That(row.HoldsOrderReservation, Is.True);
        Assert.That(await db.Set<OutboxMessage>().AnyAsync(x => x.MessageId == attempt.PublicId, Ct), Is.False);
    }

    [Test]
    public async Task Outbox_identity_conflict_rolls_back_native_settlement()
    {
        var snapshot = await SeedOrderAsync();
        var attempt = await SeedVerifiedAttemptAsync(snapshot);
        await using var db = CreateContext();
        // Pre-existing incompatible identity simulates a collision or inconsistent history.
        new OutboxPublisher(db).Enqueue(new MessageEnvelope
        {
            MessageId = attempt.PublicId, MessageType = "test.conflict", Source = "tests", Payload = "{}"
        }, MessageDestinations.Local);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var native = NativeSettlement(db);
        Assert.ThrowsAsync<DbUpdateException>(async () =>
            await Settlement(db, native).ApplyAsync(_storeId, attempt.PublicId, PardakhtNovinProvider.SystemName, Ct));
        var persisted = await ReadAttemptAsync(snapshot.OrderId);
        Assert.That(persisted.ApplicationStatus, Is.EqualTo(PaymentApplicationStatus.NotApplied));
        await AssertNativePendingAsync(snapshot.OrderId);
        Assert.That(await db.Set<OutboxMessage>().CountAsync(x => x.MessageId == attempt.PublicId, Ct), Is.EqualTo(1));
        Assert.That(await db.Set<OutboxMessage>().AnyAsync(x => x.MessageId == attempt.PublicId &&
            x.MessageType == PaymentAppliedMessage.MessageType, Ct), Is.False);
    }

    [Test]
    public async Task Committed_payment_event_can_be_dispatched_by_existing_local_transport()
    {
        var snapshot = await SeedOrderAsync();
        var attempt = await SeedVerifiedAttemptAsync(snapshot);
        await using (var db = CreateContext())
        {
            Assert.That(await Settlement(db, NativeSettlement(db)).ApplyAsync(_storeId, attempt.PublicId, PardakhtNovinProvider.SystemName, Ct),
                Is.EqualTo(OnlinePaymentSettlementOutcome.Applied));
        }

        await using var delivery = CreateContext();
        var id = await delivery.Set<OutboxMessage>().Where(x => x.MessageId == attempt.PublicId)
            .Select(x => x.Id).SingleAsync(Ct);
        var lockId = Guid.NewGuid();
        var until = DateTime.UtcNow.AddMinutes(5);
        // Same test claim setup as Messaging's LocalDeliverySqlServerTests.
        await delivery.Set<OutboxMessage>().Where(x => x.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Status, OutboxStatus.Processing)
            .SetProperty(x => x.LockId, (Guid?)lockId)
            .SetProperty(x => x.LockedUntilUtc, (DateTime?)until)
            .SetProperty(x => x.AttemptCount, 1), Ct);
        var registry = new MessageHandlerRegistry(new[]
        {
            new MessageHandlerRegistration(PaymentAppliedMessage.MessageType, PaymentAppliedMessage.Version, "test.payment")
        });
        var transport = new LocalMessageTransport(delivery, registry, new InboxStager(delivery));
        Assert.That(await transport.DispatchAsync(id, lockId, Ct), Is.True);
        Assert.That(await transport.DispatchAsync(id, lockId, Ct), Is.False);
        var inbox = await delivery.Set<InboxMessage>().AsNoTracking().SingleAsync(
            x => x.MessageId == attempt.PublicId && x.ConsumerName == "test.payment", Ct);
        Assert.That(inbox.Status, Is.EqualTo(InboxStatus.Received));
        Assert.That(await delivery.Set<OutboxMessage>().AnyAsync(x => x.Id == id &&
            x.Status == OutboxStatus.Published, Ct), Is.True);
    }

    [Test]
    public async Task Storefront_payment_reads_require_original_and_current_order_ownership()
    {
        var snapshot = await SeedOrderAsync();
        var attempt = await SeedVerifiedAttemptAsync(snapshot);
        await using var db = CreateContext();
        var queries = new StorefrontPaymentQueries(db);
        var payment = await queries.FindAsync(snapshot.CustomerId, _storeId, attempt.PublicId, Ct);
        Assert.That(payment.PaymentId, Is.EqualTo(attempt.PublicId));
        Assert.That(payment.Amount, Is.EqualTo(1000L));
        Assert.That(payment.CurrencyCode, Is.EqualTo("IRR"));
        Assert.That(payment.Status, Is.EqualTo("succeeded"));
        Assert.That(payment.ApplicationStatus, Is.EqualTo("not_applied"));
        Assert.That(payment.IsOrderPaid, Is.False);
        Assert.That(payment.RequiresReconciliation, Is.True);
        Assert.That(payment.RedirectUrl, Is.Null);

        Assert.That(await queries.FindAsync(int.MaxValue, _storeId, attempt.PublicId, Ct), Is.Null);
        Assert.That(await queries.FindAsync(snapshot.CustomerId, int.MaxValue, attempt.PublicId, Ct), Is.Null);
        Assert.That(await queries.FindExistingAsync(snapshot.CustomerId, _storeId, snapshot.OrderId,
            Guid.NewGuid(), Ct), Is.Null);
        Assert.That(await queries.FindExistingAsync(snapshot.CustomerId, _storeId, snapshot.OrderId,
            snapshot.IdempotencyKey, Ct), Is.EqualTo(payment));
        var page = await queries.ListAsync(snapshot.CustomerId, _storeId, snapshot.OrderId,
            new BonakMarket.StorefrontApi.Models.PageRequest { Page = 1, PageSize = 1 }, Ct);
        Assert.That(page.TotalCount, Is.EqualTo(1));
        Assert.That(page.Items.Single(), Is.EqualTo(payment));

        await db.Set<Order>().Where(x => x.Id == snapshot.OrderId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.OrderGuid, Guid.NewGuid()), Ct);
        Assert.That(await queries.FindAsync(snapshot.CustomerId, _storeId, attempt.PublicId, Ct), Is.Null);
        Assert.That(await queries.FindExistingAsync(snapshot.CustomerId, _storeId, snapshot.OrderId,
            snapshot.IdempotencyKey, Ct), Is.Null);
    }

    [Test]
    public async Task Reconciliation_detects_stale_waiting_without_mutating_or_releasing_attempt()
    {
        var snapshot = await SeedOrderAsync();
        var attempt = await SeedAwaitingAttemptAsync(snapshot);
        await using var db = CreateContext();
        var queries = new PaymentReconciliationQueries(db);
        var recent = await queries.Candidates(_storeId, DateTime.UtcNow)
            .AnyAsync(x => x.PaymentId == attempt.PublicId, Ct);
        Assert.That(recent, Is.False);

        var stale = await queries.Candidates(_storeId, DateTime.UtcNow.AddMinutes(31))
            .SingleAsync(x => x.PaymentId == attempt.PublicId, Ct);
        Assert.That(stale.Reason, Is.EqualTo("AwaitingReview"));
        Assert.That(stale.HoldsReservation, Is.True);
        Assert.That(await queries.Candidates(int.MaxValue, DateTime.UtcNow.AddHours(1))
            .AnyAsync(x => x.PaymentId == attempt.PublicId, Ct), Is.False);
        var persisted = await ReadAttemptAsync(snapshot.OrderId);
        Assert.That(persisted.Revision, Is.EqualTo(attempt.Revision));
        Assert.That(persisted.Status, Is.EqualTo(PaymentAttemptStatus.AwaitingPayment));
    }

    [Test]
    public async Task Reconciliation_distinguishes_amount_mismatch_and_verified_unapplied()
    {
        var snapshot = await SeedOrderAsync();
        var attempt = await SeedAwaitingAttemptAsync(snapshot);
        await using var db = CreateContext();
        var row = await db.Set<PaymentAttempt>().SingleAsync(x => x.Id == attempt.Id, Ct);
        row.BeginVerification(DateTime.UtcNow);
        row.RecordConfirmationObservation(0, "1234", 999, false, DateTime.UtcNow);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        var verifiedSnapshot = await SeedOrderAsync();
        var verified = await SeedVerifiedAttemptAsync(verifiedSnapshot);
        var queries = new PaymentReconciliationQueries(db);
        var mismatch = await queries.Candidates(_storeId, DateTime.UtcNow)
            .SingleAsync(x => x.PaymentId == attempt.PublicId, Ct);
        Assert.That(mismatch.Reason, Is.EqualTo("AmountMismatch"));
        Assert.That(mismatch.ConfirmationReportedAmount, Is.EqualTo(999L));
        var notApplied = await queries.Candidates(_storeId, DateTime.UtcNow)
            .SingleAsync(x => x.PaymentId == verified.PublicId, Ct);
        Assert.That(notApplied.Reason, Is.EqualTo("VerifiedNotApplied"));
        await AssertNativePendingAsync(snapshot.OrderId);
        await AssertNativePendingAsync(verifiedSnapshot.OrderId);
    }

    [Test]
    public async Task Placement_evidence_is_scoped_durable_and_required_for_payment_snapshot()
    {
        var snapshot = await SeedOrderAsync();
        await using var db = CreateContext();
        var store = new BonakMarket.StorefrontApi.Services.CheckoutPlacementEvidenceStore(db);
        var resolver = new OnlinePaymentPlacementResolver(db, store);
        Assert.That(await resolver.ResolveAsync(snapshot.CustomerId, snapshot.StoreId, snapshot.OrderId,
            snapshot.IdempotencyKey, Ct), Is.Null);
        var receipt = new BonakMarket.StorefrontApi.Services.CheckoutPlacementEvidence(snapshot.OrderGuid,
            snapshot.CustomerId, snapshot.StoreId, PardakhtNovinProvider.SystemName,
            snapshot.Amount, "IRR", DateTime.UtcNow);

        // Storefront's existing reservation transaction owns the evidence write.
        await using (var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, Ct))
        {
            await store.StageAsync(receipt, Ct);
            await db.SaveChangesAsync(Ct);
            await transaction.RollbackAsync(Ct);
        }
        db.ChangeTracker.Clear();
        Assert.That(await store.ReadAsync(snapshot.CustomerId, snapshot.StoreId, snapshot.OrderGuid, Ct), Is.Null);

        await using (var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, Ct))
        {
            await store.StageAsync(receipt, Ct);
            await db.SaveChangesAsync(Ct);
            await transaction.CommitAsync(Ct);
        }
        db.ChangeTracker.Clear();
        Assert.That(await resolver.ResolveAsync(snapshot.CustomerId, snapshot.StoreId, snapshot.OrderId,
            snapshot.IdempotencyKey, Ct), Is.EqualTo(snapshot));
        Assert.That(await resolver.ResolveAsync(int.MaxValue, snapshot.StoreId, snapshot.OrderId,
            snapshot.IdempotencyKey, Ct), Is.Null);
        Assert.That(await store.ReadAsync(snapshot.CustomerId, int.MaxValue, snapshot.OrderGuid, Ct), Is.Null);

        await using (var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, Ct))
        {
            Assert.ThrowsAsync<InvalidOperationException>(async () => await store.StageAsync(receipt, Ct));
        }
    }

    [Test]
    public async Task Independent_gateway_credentials_can_coexist_without_exposing_plaintext()
    {
        const string merchant = "d860dc5c-788b-48e1-abf5-5e3636cffc4a";
        await using var db = CreateContext();
        var zarinpal = new BonakMarket.PaymentGateway.Providers.Zarinpal.ZarinpalConfigurationService(db, _protection).CredentialStore;
        var pna = new PardakhtNovinConfigurationService(db, _protection).CredentialStore;
        var before = await pna.ReadAsync(_storeId, Ct);
        var state = await zarinpal.ReadAsync(_storeId, Ct);

        Assert.That(await zarinpal.SaveAsync(_storeId, state.ConfigurationId, "bad", Ct),
            Is.EqualTo(MerchantConfigurationStatus.InvalidCredential));
        Assert.That(await zarinpal.SaveAsync(_storeId, state.ConfigurationId, merchant, Ct),
            Is.EqualTo(MerchantConfigurationStatus.Saved));
        var stored = await zarinpal.ReadAsync(_storeId, Ct);
        Assert.That(stored.Ciphertext, Is.Not.EqualTo(merchant));
        Assert.That(zarinpal.IsConfigured(stored, _storeId), Is.True);
        Assert.That(await zarinpal.SaveAsync(_storeId, state.ConfigurationId, merchant, Ct),
            Is.EqualTo(MerchantConfigurationStatus.StaleConfiguration));
        var after = await pna.ReadAsync(_storeId, Ct);
        Assert.That(after.ConfigurationId, Is.EqualTo(before.ConfigurationId));
        Assert.That(after.Ciphertext, Is.EqualTo(before.Ciphertext));
        Assert.That((await zarinpal.ReadAsync(int.MaxValue, Ct)).ConfigurationId, Is.EqualTo(Guid.Empty));

        var order = await SeedOrderAsync(ZarinpalProvider.SystemName);
        var snapshot = new OnlinePaymentSnapshot(order.OrderId, order.OrderGuid, order.CustomerId,
            order.StoreId, order.Amount, order.BaseCurrencyCode, order.IdempotencyKey, ZarinpalProvider.SystemName);
        string authority = "A" + order.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(35, '0');
        await using var flowDb = CreateContext();
        var configs = new ZarinpalConfigurationService(flowDb, _protection);
        var payments = new Mock<IPaymentService>();
        payments.Setup(x => x.IsPaymentProviderEnabledAsync(ZarinpalProvider.SystemName, _storeId)).ReturnsAsync(true);
        using var saleHandler = new FakeBank(async cancellationToken =>
        {
            var row = await ReadAttemptAsync(snapshot.OrderId);
            Assert.That(row.Status, Is.EqualTo(PaymentAttemptStatus.Initiating));
            Assert.That(row.HoldsOrderReservation, Is.True);
            Assert.That(flowDb.Database.CurrentTransaction, Is.Null);
            return Reply(JsonSerializer.Serialize(new
            {
                data = new { code = 100, authority },
                errors = Array.Empty<int>()
            }));
        });
        using var saleHttp = new HttpClient(saleHandler);
        var coordinator = new OnlinePaymentCoordinator<string, ZarinpalCallbackInput>(flowDb, payments.Object,
            OnlinePaymentAdapters.Zarinpal(configs, new(saleHttp)));
        var started = await coordinator.StartAsync(snapshot, Ct);
        Assert.That(started.Outcome, Is.EqualTo(OnlinePaymentStartOutcome.AwaitingPayment));
        Assert.That(started.Handoff.Method, Is.EqualTo("GET"));
        Assert.That(started.Handoff.Url.AbsoluteUri, Is.EqualTo("https://www.zarinpal.com/pg/StartPay/" + authority));
        Assert.That((await coordinator.StartAsync(snapshot, Ct)).Handoff, Is.Null);
        Assert.That(saleHandler.Calls, Is.EqualTo(1));
        var attempt = await ReadAttemptAsync(snapshot.OrderId);
        using var verifyHandler = new FakeBank(async cancellationToken =>
        {
            var row = await ReadAttemptAsync(snapshot.OrderId);
            Assert.That(row.Status, Is.EqualTo(PaymentAttemptStatus.Verifying));
            Assert.That(row.ConfirmationStartedOnUtc, Is.Not.Null);
            Assert.That(flowDb.Database.CurrentTransaction, Is.Null);
            return Reply("""{"data":{"code":101,"ref_id":123456},"errors":[]}""");
        });
        using var verifyHttp = new HttpClient(verifyHandler);
        var confirm = new OnlinePaymentCoordinator<string, ZarinpalCallbackInput>(flowDb, payments.Object,
            OnlinePaymentAdapters.Zarinpal(configs, new(verifyHttp)));
        Assert.That(await confirm.ConfirmCallbackAsync(_storeId, attempt.PublicId, new(authority, "NOK"), Ct),
            Is.EqualTo(OnlinePaymentCallbackOutcome.UnsuccessfulBrowserReturn));
        Assert.That(verifyHandler.Calls, Is.Zero);
        Assert.That((await ReadAttemptAsync(snapshot.OrderId)).HoldsOrderReservation, Is.True);
        Assert.That(await confirm.ConfirmCallbackAsync(_storeId, attempt.PublicId, new(authority, "OK"), Ct),
            Is.EqualTo(OnlinePaymentCallbackOutcome.AlreadyVerified));
        Assert.That(await confirm.ConfirmCallbackAsync(_storeId, attempt.PublicId, new(authority, "OK"), Ct),
            Is.EqualTo(OnlinePaymentCallbackOutcome.AlreadyVerified));
        Assert.That(verifyHandler.Calls, Is.EqualTo(1));

        var final = await ReadAttemptAsync(snapshot.OrderId);
        Assert.That(final.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
        Assert.That(final.ConfirmationReferenceId, Is.EqualTo("123456"));
        Assert.That(final.ReferenceId, Is.EqualTo("123456"));
        Assert.That(final.VerifiedOnUtc, Is.Not.Null);
        Assert.That(final.HoldsOrderReservation, Is.True);
        Assert.That(await new PaymentReconciliationQueries(flowDb).Candidates(_storeId, DateTime.UtcNow, "zarinpal")
            .AnyAsync(x => x.PaymentId == attempt.PublicId, Ct), Is.True);
        await AssertNativePendingAsync(snapshot.OrderId);
    }

    [Test]
    public async Task Admin_history_filters_by_provider_and_store_without_mutating_attempts()
    {
        var snapshot = await SeedOrderAsync();
        var attempt = await SeedAwaitingAttemptAsync(snapshot);
        await using var db = CreateContext();
        var queries = new PaymentHistoryQueries(db);
        var row = await queries.Rows(_storeId, "pna").SingleAsync(x => x.PaymentId == attempt.PublicId, Ct);
        Assert.That(row.Provider, Is.EqualTo("pna"));
        Assert.That(row.Amount, Is.EqualTo(1000L));
        Assert.That(row.Status, Is.EqualTo((int)PaymentAttemptStatus.AwaitingPayment));
        Assert.That(await queries.Rows(_storeId, "zarinpal").AnyAsync(x => x.PaymentId == attempt.PublicId, Ct), Is.False);
        Assert.That(await queries.Rows(int.MaxValue, "all").AnyAsync(x => x.PaymentId == attempt.PublicId, Ct), Is.False);
        var filter = new PaymentHistoryFilterModel { OrderId = snapshot.OrderId, PaymentId = attempt.PublicId,
            Status = (int)PaymentAttemptStatus.AwaitingPayment, FromUtc = attempt.CreatedOnUtc.AddMinutes(-1),
            ToUtc = attempt.CreatedOnUtc.AddMinutes(1) };
        Assert.That(await queries.Rows(_storeId, "all", filter).CountAsync(Ct), Is.EqualTo(1));
        filter.OrderId = int.MaxValue;
        Assert.That(await queries.Rows(_storeId, "all", filter).AnyAsync(Ct), Is.False);
        var detail = await queries.DetailsAsync(_storeId, attempt.PublicId, Ct);
        Assert.That(detail.ReferenceId, Is.Null);
        Assert.That(detail.PaymentId, Is.EqualTo(attempt.PublicId));
        Assert.That(await queries.DetailsAsync(int.MaxValue, attempt.PublicId, Ct), Is.Null);
        Assert.That((await ReadAttemptAsync(snapshot.OrderId)).Revision, Is.EqualTo(attempt.Revision));
    }


    [TestCase(false, 0)]
    [TestCase(true, 0)]
    [TestCase(true, 45)]
    [TestCase(true, 43)]
    public async Task Behpardakht_shared_workflow_persists_form_handoff_and_callback_claim(bool confirmed, int code)
    {
        var native = await SeedOrderAsync(BehpardakhtProvider.SystemName);
        var snapshot = new OnlinePaymentSnapshot(native.OrderId, native.OrderGuid, native.CustomerId,
            native.StoreId, native.Amount, native.BaseCurrencyCode, native.IdempotencyKey, BehpardakhtProvider.SystemName);
        await using (var seed = CreateContext())
        {
            var settings = new BehpardakhtConfigurationService(seed, _protection);
            var secret = JsonSerializer.Serialize(new BehpardakhtCredentials
            {
                TerminalId = 123, UserName = "synthetic-user", Password = "synthetic-password", StandardSaleAmountConfirmed = confirmed
            });
            Assert.That(await settings.CredentialStore.SaveAsync(_storeId, Guid.Empty, secret, Ct),
                Is.EqualTo(MerchantConfigurationStatus.Saved));
        }

        string Response(string operation, string value)
            => $"<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><b:{operation}Response xmlns:b=\"http://interfaces.core.sw.bps.com/\"><return>{value}</return></b:{operation}Response></s:Body></s:Envelope>";

        await using var db = CreateContext();
        var configurations = new BehpardakhtConfigurationService(db, _protection);
        var payments = new Mock<IPaymentService>(MockBehavior.Strict);
        payments.Setup(x => x.IsPaymentProviderEnabledAsync(BehpardakhtProvider.SystemName, _storeId)).ReturnsAsync(true);
        using var saleHandler = new FakeBank(async ct =>
        {
            var row = await ReadAttemptAsync(snapshot.OrderId);
            Assert.That(row.Status, Is.EqualTo(PaymentAttemptStatus.Initiating));
            Assert.That(db.Database.CurrentTransaction, Is.Null);
            return Reply(Response("bpPayRequest", "0,AbC123"));
        });
        using var saleHttp = new HttpClient(saleHandler);
        var sale = new OnlinePaymentCoordinator<BehpardakhtCredentials, BehpardakhtCallbackInput>(db, payments.Object,
            OnlinePaymentAdapters.Behpardakht(configurations, new(saleHttp)));

        var result = await sale.StartAsync(snapshot, Ct);
        Assert.That(result.Outcome, Is.EqualTo(OnlinePaymentStartOutcome.AwaitingPayment));
        Assert.That(result.Handoff.Method, Is.EqualTo("POST"));
        Assert.That(result.Handoff.FormRefId, Is.EqualTo("AbC123"));
        Assert.That((await sale.StartAsync(snapshot, Ct)).Handoff, Is.Null);
        Assert.That(saleHandler.Calls, Is.EqualTo(1));
        var attempt = await ReadAttemptAsync(snapshot.OrderId);
        Assert.That(attempt.Authority, Is.EqualTo("AbC123"));

        int verifyCalls = 0;
        using var verifyHandler = new FakeBank(async ct =>
        {
            var row = await ReadAttemptAsync(snapshot.OrderId);
            Assert.That(row.Status, Is.EqualTo(PaymentAttemptStatus.Verifying));
            Assert.That(row.ConfirmationCandidateReferenceId, Is.EqualTo("456"));
            Assert.That(db.Database.CurrentTransaction, Is.Null);
            if (++verifyCalls == 2)
            {
                return Reply(Response("bpSettleRequest", "0"));
            }
            return Reply(Response("bpVerifySettleRequest", code.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        });
        using var verifyHttp = new HttpClient(verifyHandler);
        var confirm = new OnlinePaymentCoordinator<BehpardakhtCredentials, BehpardakhtCallbackInput>(db, payments.Object,
            OnlinePaymentAdapters.Behpardakht(configurations, new(verifyHttp)));
        var cancelled = new BehpardakhtCallbackInput("AbC123", "17",
            attempt.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), "0");
        Assert.That(await confirm.ConfirmCallbackAsync(_storeId, attempt.PublicId, cancelled, Ct),
            Is.EqualTo(OnlinePaymentCallbackOutcome.UnsuccessfulBrowserReturn));
        Assert.That(verifyHandler.Calls, Is.Zero);
        var callback = new BehpardakhtCallbackInput("AbC123", "0",
            attempt.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), "456");
        Assert.That(await confirm.ConfirmCallbackAsync(_storeId, attempt.PublicId, callback with { FinalAmount = attempt.GatewayAmount + 1 }, Ct),
            Is.EqualTo(OnlinePaymentCallbackOutcome.InvalidCorrelation));
        Assert.That(verifyHandler.Calls, Is.Zero);
        var expected = confirmed ? OnlinePaymentCallbackOutcome.AlreadyVerified : OnlinePaymentCallbackOutcome.RequiresReconciliation;
        Assert.That(await confirm.ConfirmCallbackAsync(_storeId, attempt.PublicId, callback, Ct), Is.EqualTo(expected));
        Assert.That(await confirm.ConfirmCallbackAsync(_storeId, attempt.PublicId, callback, Ct), Is.EqualTo(expected));
        Assert.That(await confirm.ConfirmCallbackAsync(_storeId, attempt.PublicId,
            callback with { SaleReferenceId = "457" }, Ct), Is.EqualTo(OnlinePaymentCallbackOutcome.InvalidCorrelation));
        Assert.That(verifyHandler.Calls, Is.EqualTo(code == 43 ? 2 : 1));
        var final = await ReadAttemptAsync(snapshot.OrderId);
        Assert.That(final.Status, Is.EqualTo(confirmed ? PaymentAttemptStatus.Succeeded : PaymentAttemptStatus.Unknown));
        Assert.That(final.ConfirmationResponseStatus, Is.EqualTo(code == 43 ? 0 : code));
        Assert.That(final.ConfirmationReferenceId, Is.EqualTo(confirmed ? "456" : null));
        Assert.That(final.ReferenceId, Is.EqualTo(confirmed ? "456" : null));
        Assert.That(final.HoldsOrderReservation, Is.True);
        Assert.That(await new PaymentReconciliationQueries(db).Candidates(_storeId, DateTime.UtcNow, "behpardakht")
            .AnyAsync(x => x.PaymentId == attempt.PublicId, Ct), Is.True);
        await AssertNativePendingAsync(snapshot.OrderId);
    }


    [TestCase(ZarinpalProvider.SystemName)]
    [TestCase(BehpardakhtProvider.SystemName)]
    public async Task Verified_other_gateway_uses_same_native_settlement_and_outbox(string provider)
    {
        // Separate store prevents synthetic history from freezing a real credential test.
        int settlementStoreId;
        await using (var seedStore = CreateContext())
        {
            var originalStore = await seedStore.Set<Store>().AsNoTracking().SingleAsync(x => x.Id == _storeId, Ct);
            var store = new Store
            {
                Name = "Settlement test " + Guid.NewGuid().ToString("N"),
                Url = "https://settlement.example.test/",
                SslEnabled = true,
                DefaultCurrencyId = originalStore.DefaultCurrencyId,
                PrimaryExchangeRateCurrencyId = originalStore.PrimaryExchangeRateCurrencyId
            };
            seedStore.Set<Store>().Add(store);
            await seedStore.SaveChangesAsync(Ct);
            settlementStoreId = store.Id;
        }
        var snapshot = await SeedOrderAsync(provider, settlementStoreId);
        string reference = snapshot.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string authority = provider == ZarinpalProvider.SystemName ? "A" + reference.PadLeft(35, '0') : "Ref" + reference;
        var now = DateTime.UtcNow;
        var attempt = new PaymentAttempt(snapshot.OrderId, snapshot.StoreId, provider, Guid.NewGuid(), Guid.NewGuid(),
            snapshot.IdempotencyKey, snapshot.Amount, snapshot.BaseCurrencyCode, PaymentAmountUnit.Rial, now);
        attempt.BindOrderIdentity(snapshot.OrderGuid, snapshot.CustomerId, now);
        attempt.BeginInitiation(now);
        attempt.RecordAuthority(authority, null, now);
        attempt.BeginVerification(now, provider == BehpardakhtProvider.SystemName ? reference : null);
        // Synthetic authoritative evidence, never manufactured by a provisional bank adapter.
        attempt.RecordVerifiedPayment(authority, reference, attempt.GatewayAmount, PaymentAmountUnit.Rial, now);
        await using (var seed = CreateContext())
        {
            seed.Set<PaymentAttempt>().Add(attempt);
            await seed.SaveChangesAsync(Ct);
        }

        await using var db = CreateContext();
        var native = NativeSettlement(db);
        var currencies = new Mock<ICurrencyService>();
        currencies.SetupGet(x => x.PrimaryCurrency).Returns(new Currency { CurrencyCode = "IRR" });
        var service = new OnlinePaymentSettlementService(db, native.Object, currencies.Object, new OutboxPublisher(db));
        Assert.That(await service.ApplyAsync(settlementStoreId, attempt.PublicId, PardakhtNovinProvider.SystemName, Ct),
            Is.EqualTo(OnlinePaymentSettlementOutcome.NotFound));
        Assert.That(await service.ApplyAsync(settlementStoreId, attempt.PublicId, provider, Ct),
            Is.EqualTo(OnlinePaymentSettlementOutcome.Applied));
        Assert.That(await service.ApplyAsync(settlementStoreId, attempt.PublicId, provider, Ct),
            Is.EqualTo(OnlinePaymentSettlementOutcome.AlreadyApplied));
        native.Verify(x => x.MarkOrderAsPaidAsync(It.IsAny<Order>()), Times.Once);

        var order = await db.Set<Order>().AsNoTracking().SingleAsync(x => x.Id == snapshot.OrderId, Ct);
        Assert.That(order.PaymentStatus, Is.EqualTo(PaymentStatus.Paid));
        Assert.That(order.CaptureTransactionId, Is.EqualTo(reference));
        Assert.That((await ReadAttemptAsync(snapshot.OrderId)).ApplicationStatus, Is.EqualTo(PaymentApplicationStatus.Applied));
        Assert.That(await db.Set<OutboxMessage>().AsNoTracking().CountAsync(x => x.MessageId == attempt.PublicId, Ct), Is.EqualTo(1));
    }

    [Test]
    public async Task Refund_claim_reserves_amount_and_applies_native_partial_and_full_once()
    {
        var attempt = await SeedPaidMellatForRefundAsync(true);
        await using var db = CreateContext();
        var native = NativeRefund(db);
        var currencies = new Mock<ICurrencyService>();
        currencies.SetupGet(x => x.PrimaryCurrency).Returns(new Currency { CurrencyCode = "IRR" });
        var stores = new Mock<IStoreContext>();
        stores.SetupGet(x => x.CurrentStore).Returns(new Store { Id = _storeId });
        int bankCalls = 0;
        var handler = new FakeBank(async ct =>
        {
            Assert.That(db.Database.CurrentTransaction, Is.Null);
            await using var check = CreateContext();
            var active = await check.Set<PaymentRefund>().AsNoTracking().SingleAsync(
                x => x.PaymentAttemptId == attempt.Id && x.HoldsReservation, ct);
            Assert.That(active.Status, Is.EqualTo(PaymentRefundStatus.Submitting));
            Assert.That(active.BankRequestId, Is.GreaterThan(int.MaxValue));
            string tracking = (++bankCalls == 1 ? "123456" : "123457");
            return Reply($"<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><b:bpRefundRequestResponse xmlns:b=\"http://interfaces.core.sw.bps.com/\"><return>0, {tracking}</return></b:bpRefundRequestResponse></s:Body></s:Envelope>");
        });
        using var http = new HttpClient(handler);
        var service = new PaymentRefundService(db, new(db, _protection), new(http), native.Object, currencies.Object, stores.Object);
        var key = Guid.NewGuid();
        var guard = new NativeOrderRefundGuard(db);
        Assert.That(await guard.BlocksNativeRefundAsync(attempt.OrderId), Is.False);
        Assert.That(await service.CreateAsync(_storeId, attempt.PublicId, key, 1001, 7, Ct), Is.False);
        Assert.That(await service.CreateAsync(int.MaxValue, attempt.PublicId, key, 400, 7, Ct), Is.False);
        Assert.That(await service.CreateAsync(_storeId, attempt.PublicId, key, 400, 7, Ct), Is.True);
        Assert.That(await guard.BlocksNativeRefundAsync(attempt.OrderId), Is.True);
        Assert.That(await service.CreateAsync(_storeId, attempt.PublicId, key, 400, 7, Ct), Is.True);
        Assert.That(await service.CreateAsync(_storeId, attempt.PublicId, key, 401, 7, Ct), Is.False);
        Assert.That(await service.CreateAsync(_storeId, attempt.PublicId, Guid.NewGuid(), 1, 7, Ct), Is.False);
        var draft = (await service.GetPageAsync(_storeId, attempt.PublicId, 1, 7, Ct)).Rows.Single();
        Assert.That(await service.SubmitAsync(_storeId, attempt.PublicId, draft.RefundId, draft.Revision, 7, Ct), Is.True);
        Assert.That(await service.SubmitAsync(_storeId, attempt.PublicId, draft.RefundId, draft.Revision, 7, Ct), Is.False);
        var pending = (await service.GetPageAsync(_storeId, attempt.PublicId, 1, 8, Ct)).Rows.Single();
        Assert.That(pending.Status, Is.EqualTo(PaymentRefundStatus.Pending));
        Assert.That(await service.SubmitAsync(_storeId, attempt.PublicId, pending.RefundId, pending.Revision, 7, Ct), Is.False);
        Assert.That(await service.CancelAsync(_storeId, attempt.PublicId, pending.RefundId, pending.Revision, 8, Ct), Is.False);
        Assert.That(await service.ReviewAsync(_storeId, attempt.PublicId, pending.RefundId, pending.Revision,
            pending.BankRequestId, 400, true, pending.Tracking, "report-1", 7, Ct), Is.False);
        Assert.That(await service.ReviewAsync(_storeId, attempt.PublicId, pending.RefundId, pending.Revision,
            pending.BankRequestId, 401, true, pending.Tracking, "report-1", 8, Ct), Is.False);
        var nativeOrder = await db.Set<Order>().AsNoTracking().SingleAsync(x => x.Id == attempt.OrderId, Ct);
        Assert.That(nativeOrder.RefundedAmount, Is.Zero);
        Assert.That(nativeOrder.PaymentStatus, Is.EqualTo(PaymentStatus.Paid));
        Assert.That(handler.Calls, Is.EqualTo(1));
        Assert.That(await service.ReviewAsync(_storeId, attempt.PublicId, pending.RefundId, pending.Revision,
            pending.BankRequestId, 400, true, pending.Tracking, "report-1", 8, Ct), Is.True);
        Assert.That(await service.ReviewAsync(_storeId, attempt.PublicId, pending.RefundId, pending.Revision,
            pending.BankRequestId, 400, true, pending.Tracking, "report-1", 8, Ct), Is.False);

        Assert.That(await service.CreateAsync(_storeId, attempt.PublicId, Guid.NewGuid(), 601, 7, Ct), Is.False);
        Assert.That(await service.CreateAsync(_storeId, attempt.PublicId, Guid.NewGuid(), 600, 7, Ct), Is.True);
        var next = (await service.GetPageAsync(_storeId, attempt.PublicId, 1, 7, Ct)).Rows.First();
        Assert.That(await service.SubmitAsync(_storeId, attempt.PublicId, next.RefundId, next.Revision, 7, Ct), Is.True);
        next = (await service.GetPageAsync(_storeId, attempt.PublicId, 1, 8, Ct)).Rows.First();
        Assert.That(await service.ReviewAsync(_storeId, attempt.PublicId, next.RefundId, next.Revision,
            next.BankRequestId, 600, true, next.Tracking, "report-2", 8, Ct), Is.True);
        var final = await db.Set<Order>().AsNoTracking().SingleAsync(x => x.Id == attempt.OrderId, Ct);
        Assert.That(final.RefundedAmount, Is.EqualTo(1000m));
        Assert.That(final.PaymentStatus, Is.EqualTo(PaymentStatus.Refunded));
        Assert.That(await guard.BlocksNativeRefundAsync(attempt.OrderId), Is.True);
        Assert.That(handler.Calls, Is.EqualTo(2));
        native.Verify(x => x.ApplyConfirmedExternalRefundAsync(It.IsAny<Order>(), It.IsAny<decimal>(), It.IsAny<decimal>()), Times.Exactly(2));
        Assert.That(await service.CreateAsync(_storeId, attempt.PublicId, Guid.NewGuid(), 1, 7, Ct), Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Unconfirmed_contract_or_lost_reply_never_allows_unsafe_refund_replay(bool contract)
    {
        var attempt = await SeedPaidMellatForRefundAsync(contract);
        await using var db = CreateContext();
        var currencies = new Mock<ICurrencyService>();
        currencies.SetupGet(x => x.PrimaryCurrency).Returns(new Currency { CurrencyCode = "IRR" });
        var stores = new Mock<IStoreContext>();
        stores.SetupGet(x => x.CurrentStore).Returns(new Store { Id = _storeId });
        using var handler = new FakeBank(_ => Task.FromResult(Reply("", HttpStatusCode.ServiceUnavailable)));
        using var http = new HttpClient(handler);
        var native = NativeRefund(db);
        var service = new PaymentRefundService(db, new(db, _protection), new(http), native.Object, currencies.Object, stores.Object);
        Assert.That(await service.CreateAsync(_storeId, attempt.PublicId, Guid.NewGuid(), 1000, 7, Ct), Is.True);
        var draft = (await service.GetPageAsync(_storeId, attempt.PublicId, 1, 7, Ct)).Rows.Single();
        Assert.That(await service.SubmitAsync(_storeId, attempt.PublicId, draft.RefundId, draft.Revision, 7, Ct), Is.EqualTo(contract));
        var current = (await service.GetPageAsync(_storeId, attempt.PublicId, 1, 7, Ct)).Rows.Single();
        Assert.That(current.Status, Is.EqualTo(contract ? PaymentRefundStatus.Unknown : PaymentRefundStatus.Draft));
        if (contract)
        {
            Assert.That(await service.SubmitAsync(_storeId, attempt.PublicId, current.RefundId, current.Revision, 7, Ct), Is.False);
            Assert.That(await service.CancelAsync(_storeId, attempt.PublicId, current.RefundId, current.Revision, 7, Ct), Is.False);
            Assert.That(await service.CreateAsync(_storeId, attempt.PublicId, Guid.NewGuid(), 1, 7, Ct), Is.False);
        }
        else
        {
            Assert.That(await service.CancelAsync(_storeId, attempt.PublicId, current.RefundId, current.Revision, 7, Ct), Is.True);
        }
        Assert.That(handler.Calls, Is.EqualTo(contract ? 1 : 0));
        Assert.That((await db.Set<Order>().AsNoTracking().SingleAsync(x => x.Id == attempt.OrderId, Ct)).RefundedAmount, Is.Zero);
        native.Verify(x => x.ApplyConfirmedExternalRefundAsync(It.IsAny<Order>(), It.IsAny<decimal>(), It.IsAny<decimal>()), Times.Never);
    }

    private async Task<PaymentAttempt> SeedPaidMellatForRefundAsync(bool contract)
    {
        var snapshot = await SeedOrderAsync(BehpardakhtProvider.SystemName);
        await using var db = CreateContext();
        var settings = new BehpardakhtConfigurationService(db, _protection);
        var secret = JsonSerializer.Serialize(new BehpardakhtCredentials
        {
            TerminalId = 123, UserName = "synthetic-user", Password = "synthetic-password",
            StandardSaleAmountConfirmed = true, RefundContractConfirmed = contract
        });
        Assert.That(await settings.CredentialStore.SaveAsync(_storeId, Guid.Empty, secret, Ct),
            Is.EqualTo(MerchantConfigurationStatus.Saved));
        var config = await settings.CredentialStore.ReadAsync(_storeId, Ct);
        var now = DateTime.UtcNow;
        var attempt = new PaymentAttempt(snapshot.OrderId, _storeId, BehpardakhtProvider.SystemName,
            config.AccountId, config.ConfigurationId, snapshot.IdempotencyKey, snapshot.Amount, "IRR",
            PaymentAmountUnit.Rial, now);
        attempt.BindOrderIdentity(snapshot.OrderGuid, snapshot.CustomerId, now);
        attempt.BeginInitiation(now);
        attempt.RecordAuthority("AbC123", null, now);
        attempt.BeginVerification(now, "456");
        attempt.RecordVerifiedPayment("AbC123", "456", attempt.GatewayAmount, PaymentAmountUnit.Rial, now);
        attempt.MarkApplied(now);
        db.Set<PaymentAttempt>().Add(attempt);
        var order = await db.Set<Order>().SingleAsync(x => x.Id == snapshot.OrderId, Ct);
        order.PaymentStatus = PaymentStatus.Paid;
        order.PaidDateUtc = now;
        order.AuthorizationTransactionId = attempt.Authority;
        order.CaptureTransactionId = attempt.ReferenceId;
        await db.SaveChangesAsync(Ct);
        return attempt;
    }

    private static Mock<IOrderProcessingService> NativeRefund(SmartDbContext db)
    {
        var native = new Mock<IOrderProcessingService>(MockBehavior.Strict);
        native.Setup(x => x.ApplyConfirmedExternalRefundAsync(It.IsAny<Order>(), It.IsAny<decimal>(), It.IsAny<decimal>()))
            .Returns(async (Order order, decimal amount, decimal expectedBefore) =>
        {
            Assert.That(db.Database.CurrentTransaction, Is.Not.Null);
            Assert.That(order.RefundedAmount, Is.EqualTo(expectedBefore));
            order.RefundedAmount += amount;
            order.PaymentStatus = order.RefundedAmount == order.OrderTotal
                ? PaymentStatus.Refunded : PaymentStatus.PartiallyRefunded;
            await db.SaveChangesAsync(Ct);
        });
        return native;
    }

    [Test]
    public async Task Pna_inquiry_recovery_uses_existing_claim_and_never_repeats_confirm()
    {
        var snapshot = await SeedOrderAsync();
        var attempt = await SeedAwaitingAttemptAsync(snapshot);
        await using var db = CreateContext();
        using var confirmationHandler = new FakeBank(_ => Task.FromResult(Reply("", HttpStatusCode.ServiceUnavailable)));
        using var confirmationHttp = new HttpClient(confirmationHandler);
        var coordinator = Coordinator(db, confirmationHttp);
        Assert.That(await coordinator.ConfirmCallbackAsync(_storeId, attempt.PublicId, attempt.Authority, Ct),
            Is.EqualTo(OnlinePaymentCallbackOutcome.RequiresReconciliation));
        var pending = await ReadAttemptAsync(snapshot.OrderId);
        Assert.That(pending.Status, Is.EqualTo(PaymentAttemptStatus.Unknown));
        var response = JsonSerializer.Serialize(new { status = 2, token = attempt.Authority, amount = 1000, rrn = "123456789012" });
        using var inquiryHandler = new FakeBank(_ => Task.FromResult(Reply(response)));
        using var inquiryHttp = new HttpClient(inquiryHandler);
        var result = await new PardakhtNovinClient(inquiryHttp).InquiryAsync(pending, Pin, Ct);
        Assert.That(await coordinator.PersistRecoveredPardakhtNovinAsync(pending, result, Ct), Is.True);
        Assert.That(await coordinator.PersistRecoveredPardakhtNovinAsync(pending, result, Ct), Is.False);
        var recovered = await ReadAttemptAsync(snapshot.OrderId);
        Assert.That(recovered.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
        Assert.That(recovered.ReferenceId, Is.EqualTo("123456789012"));
        Assert.That(recovered.HoldsOrderReservation, Is.True);
        Assert.That(recovered.ApplicationStatus, Is.EqualTo(PaymentApplicationStatus.NotApplied));
        Assert.That(confirmationHandler.Calls, Is.EqualTo(1));
        Assert.That(inquiryHandler.Calls, Is.EqualTo(1));
        await AssertNativePendingAsync(snapshot.OrderId);
    }

    private async Task<PaymentAttempt> SeedVerifiedAttemptAsync(OnlinePaymentSnapshot snapshot)
    {
        var attempt = await SeedAwaitingAttemptAsync(snapshot);
        await using var db = CreateContext();
        var row = await db.Set<PaymentAttempt>().SingleAsync(x => x.Id == attempt.Id, Ct);
        row.BeginVerification(DateTime.UtcNow);
        // Synthetic authoritative evidence: NOT produced by the provisional REST adapter.
        row.RecordVerifiedPayment(row.Authority, "ref-" + row.Id, row.GatewayAmount, PaymentAmountUnit.Rial, DateTime.UtcNow);
        await db.SaveChangesAsync(Ct);
        return row;
    }

    private static Mock<IOrderProcessingService> NativeSettlement(SmartDbContext db, bool failAfterSave = false)
    {
        // Test the transaction boundary with a mocked native service that performs a real
        // SaveChanges. This does not claim coverage of real native event consumers.
        var native = new Mock<IOrderProcessingService>(MockBehavior.Strict);
        native.Setup(x => x.MarkOrderAsPaidAsync(It.IsAny<Order>())).Returns(async (Order order) =>
        {
            Assert.That(db.Database.CurrentTransaction, Is.Not.Null);
            order.PaymentStatus = PaymentStatus.Paid;
            order.PaidDateUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(Ct);
            if (failAfterSave)
            {
                throw new InvalidOperationException("synthetic native failure");
            }
        });
        return native;
    }

    private static OnlinePaymentSettlementService Settlement(SmartDbContext db,
        Mock<IOrderProcessingService> native, string currencyCode = "IRR")
    {
        var currencies = new Mock<ICurrencyService>();
        currencies.SetupGet(x => x.PrimaryCurrency).Returns(new Currency { CurrencyCode = currencyCode });
        return new(db, native.Object, currencies.Object, new OutboxPublisher(db));
    }

    private SmartDbContext CreateContext(bool includePayment = true)
    {
        var builder = new DbContextOptionsBuilder<SmartDbContext>().UseDbFactory(factory =>
        {
            factory.AddModelAssembly(typeof(SmartDbContext).Assembly);
            factory.AddModelAssembly(typeof(OutboxMessage).Assembly);
            if (includePayment)
            {
                factory.AddModelAssembly(typeof(PaymentAttempt).Assembly);
            }
        });
        return new SmartDbContext((DbContextOptions<SmartDbContext>)builder.Options);
    }

    private void ApplyPaymentMigration()
    {
        using var services = new ServiceCollection()
            .AddFluentMigratorCore()
            .ConfigureRunner(r => r.AddSqlServer().WithGlobalConnectionString(_connection)
                .ScanIn(typeof(PaymentAttempt).Assembly).For.Migrations())
            .BuildServiceProvider();
        using var scope = services.CreateScope();
        var runner = (MigrationRunner)scope.ServiceProvider.GetRequiredService<IMigrationRunner>();
        var conventions = scope.ServiceProvider.GetRequiredService<IMigrationRunnerConventions>();
        var versions = scope.ServiceProvider.GetRequiredService<IVersionLoader>();
        versions.LoadVersionInfo();
        var migration = new BonakMarket.PaymentGateway.Migrations.Initial();
        runner.ApplyMigrationUp(conventions.GetMigrationInfoForMigration(migration), true);
        var confirmation = new BonakMarket.PaymentGateway.Migrations.ConfirmationObservation();
        runner.ApplyMigrationUp(conventions.GetMigrationInfoForMigration(confirmation), true);
        var identity = new BonakMarket.PaymentGateway.Migrations.OriginalOrderIdentity();
        runner.ApplyMigrationUp(conventions.GetMigrationInfoForMigration(identity), true);
        var candidate = new BonakMarket.PaymentGateway.Migrations.ConfirmationCandidateReference();
        runner.ApplyMigrationUp(conventions.GetMigrationInfoForMigration(candidate), true);
        var refund = new BonakMarket.PaymentGateway.Migrations.RefundFoundation();
        runner.ApplyMigrationUp(conventions.GetMigrationInfoForMigration(refund), true);
        versions.LoadVersionInfo();
        Assert.That(versions.VersionInfo.AppliedMigrations().Count(), Is.EqualTo(5));
    }

    private async Task<OnlinePaymentSnapshot> SeedOrderAsync(string provider = PardakhtNovinProvider.SystemName, int? storeId = null)
    {
        await using var db = CreateContext();
        var suffix = Guid.NewGuid().ToString("N");
        var customer = new Customer { Active = true, Username = "pna-" + suffix,
            Email = suffix + "@example.test", CreatedOnUtc = DateTime.UtcNow, LastActivityDateUtc = DateTime.UtcNow };
        db.Customers.Add(customer);
        await db.SaveChangesAsync(Ct);
        var order = new Order { CustomerId = customer.Id, StoreId = storeId ?? _storeId,
            OrderGuid = Guid.NewGuid(), OrderTotal = 1000m, OrderStatus = OrderStatus.Pending,
            PaymentStatus = PaymentStatus.Pending, PaymentMethodSystemName = provider,
            CustomerCurrencyCode = "IRT", CurrencyRate = 0.1m,
            CreatedOnUtc = DateTime.UtcNow, UpdatedOnUtc = DateTime.UtcNow };
        db.Set<Order>().Add(order);
        await db.SaveChangesAsync(Ct);
        return new(order.Id, order.OrderGuid, customer.Id, order.StoreId, order.OrderTotal, "IRR", Guid.NewGuid(), provider);
    }

    private OnlinePaymentCoordinator<string, string> Coordinator(SmartDbContext db, HttpClient http)
    {
        var payments = new Mock<IPaymentService>();
        payments.Setup(x => x.IsPaymentProviderEnabledAsync(PardakhtNovinProvider.SystemName, It.IsAny<int>())).ReturnsAsync(true);
        var configurations = new PardakhtNovinConfigurationService(db, _protection);
        return new(db, payments.Object, OnlinePaymentAdapters.PardakhtNovin(configurations, new PardakhtNovinClient(http)));
    }

    private async Task<PaymentAttempt> ReadAttemptAsync(int orderId)
    {
        await using var db = CreateContext();
        return await db.Set<PaymentAttempt>().AsNoTracking().SingleAsync(x => x.OrderId == orderId, Ct);
    }

    private async Task AssertNativePendingAsync(int orderId)
    {
        await using var db = CreateContext();
        var order = await db.Set<Order>().AsNoTracking().SingleAsync(x => x.Id == orderId, Ct);
        Assert.That(order.PaymentStatus, Is.EqualTo(PaymentStatus.Pending));
    }

    private static HttpResponseMessage Reply(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class FakeBank(Func<CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            return respond(cancellationToken);
        }
    }
}
