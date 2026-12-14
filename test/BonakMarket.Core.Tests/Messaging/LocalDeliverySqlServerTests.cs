using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BonakMarket.Core.Messaging;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.MultiSms.Configuration;
using BonakMarket.MultiSms.Domain;
using BonakMarket.MultiSms.Services;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Configuration;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;
using BonakMarket.Messaging.Services;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.Messaging;

/// <summary>
/// Opt-in SQL Server integration tests. Each test creates and removes a unique
/// database. No installed BonakMarket database is modified.
/// </summary>
[TestFixture, NonParallelizable, Category("SqlServerIntegration")]
public sealed class LocalDeliverySqlServerTests
{
    private string _connectionString;

    [SetUp]
    public async Task SetUp()
    {
        var connection = Environment.GetEnvironmentVariable("BONAKMARKET_MESSAGING_TEST_SQLSERVER");
        if (string.IsNullOrWhiteSpace(connection))
        {
            Assert.Ignore("Supply a SQL Server test connection with create/drop database permission.");
        }

        var builder = new SqlConnectionStringBuilder(connection)
        {
            InitialCatalog = "BonakMarketMessagingTests_" + Guid.NewGuid().ToString("N"),
            AttachDBFilename = string.Empty,
            Pooling = false,
            MultipleActiveResultSets = false
        };
        _connectionString = builder.ConnectionString;

        try
        {
            await using var db = CreateContext();
            Assert.That(await db.Database.EnsureCreatedAsync(), Is.True);
        }
        catch
        {
            await DeleteDatabaseAsync();
            throw;
        }
    }

    [TearDown]
    public Task TearDown() => DeleteDatabaseAsync();

    [Test]
    public async Task RollbackRemovesBusinessRecordAndOutboxTogether()
    {
        await using (var db = CreateContext())
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.Set<MessagingTestRecord>().Add(new MessagingTestRecord { Name = "customer" });
            new OutboxPublisher(db).Enqueue(CreateEnvelope(), MessageDestinations.Local);
            await db.SaveChangesAsync();
            await transaction.RollbackAsync();
        }

        await using var check = CreateContext();
        Assert.That(await check.Set<MessagingTestRecord>().CountAsync(), Is.Zero);
        Assert.That(await check.Set<OutboxMessage>().CountAsync(), Is.Zero);
    }

    [Test]
    public async Task CommitsBusinessRecordAndOutboxTogether()
    {
        await using (var db = CreateContext())
        {
            db.Set<MessagingTestRecord>().Add(new MessagingTestRecord { Name = "customer" });
            new OutboxPublisher(db).Enqueue(CreateEnvelope(), MessageDestinations.Local);
            await db.SaveChangesAsync();
        }

        await using var check = CreateContext();
        Assert.That(await check.Set<MessagingTestRecord>().CountAsync(), Is.EqualTo(1));
        Assert.That(await check.Set<OutboxMessage>().CountAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task DispatchAtomicallyCreatesIndependentInboxRows()
    {
        var envelope = CreateEnvelope();
        var claim = await SeedClaimAsync(envelope);
        await using var db = CreateContext();
        var transport = CreateTransport(db);

        Assert.That(await transport.DispatchAsync(claim.Id, claim.LockId, CancellationToken.None), Is.True);
        Assert.That(await transport.DispatchAsync(claim.Id, claim.LockId, CancellationToken.None), Is.False);

        var rows = await db.Set<InboxMessage>().AsNoTracking().OrderBy(x => x.ConsumerName).ToListAsync();
        var outbox = await db.Set<OutboxMessage>().AsNoTracking().SingleAsync();
        Assert.That(rows.Select(x => x.ConsumerName), Is.EqualTo(new[] { "erp", "notification" }));
        Assert.That(rows.All(x => x.MessageId == envelope.MessageId && x.Status == InboxStatus.Received), Is.True);
        Assert.That(outbox.Status, Is.EqualTo(OutboxStatus.Published));
        Assert.That(outbox.LockId, Is.Null);
    }

    [Test]
    public async Task IdentityConflictRollsBackPublishedStateAndFanOut()
    {
        var envelope = CreateEnvelope();
        var claim = await SeedClaimAsync(envelope);
        await using var db = CreateContext();
        var receiver = CreateReceiver(db);
        await receiver.ReceiveAsync(envelope with { Payload = "{\"conflict\":true}" }, "erp");

        var transport = CreateTransport(db);
        Assert.ThrowsAsync<MessageRoutingException>(async () =>
            await transport.DispatchAsync(claim.Id, claim.LockId, CancellationToken.None));

        var outbox = await db.Set<OutboxMessage>().AsNoTracking().SingleAsync();
        Assert.That(outbox.Status, Is.EqualTo(OutboxStatus.Processing));
        Assert.That(outbox.LockId, Is.EqualTo(claim.LockId));
        Assert.That(await db.Set<InboxMessage>().CountAsync(), Is.EqualTo(1));
        Assert.That(await db.Set<InboxMessage>().AnyAsync(x => x.ConsumerName == "notification"), Is.False);
    }

    [Test]
    public async Task RejectsExpiredOrForeignLease()
    {
        var claim = await SeedClaimAsync(CreateEnvelope());
        await using var db = CreateContext();
        var transport = CreateTransport(db);
        Assert.That(await transport.DispatchAsync(claim.Id, Guid.NewGuid(), CancellationToken.None), Is.False);

        var expired = DateTime.UtcNow.AddMinutes(-1);
        await db.Set<OutboxMessage>().ExecuteUpdateAsync(s =>
            s.SetProperty(x => x.LockedUntilUtc, (DateTime?)expired));
        Assert.That(await transport.DispatchAsync(claim.Id, claim.LockId, CancellationToken.None), Is.False);
        Assert.That(await db.Set<InboxMessage>().CountAsync(), Is.Zero);
    }

    [Test]
    public async Task DuplicateReceiptPreservesSuccessfulState()
    {
        var envelope = CreateEnvelope();
        await using var db = CreateContext();
        var receiver = CreateReceiver(db);
        Assert.That(await receiver.ReceiveAsync(envelope, "erp"), Is.True);

        await db.Set<InboxMessage>().ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Status, InboxStatus.Processed)
            .SetProperty(x => x.AttemptCount, 1));
        Assert.That(await receiver.ReceiveAsync(envelope, "erp"), Is.False);
        var row = await db.Set<InboxMessage>().AsNoTracking().SingleAsync();
        Assert.That(row.Status, Is.EqualTo(InboxStatus.Processed));
        Assert.That(row.AttemptCount, Is.EqualTo(1));
    }

    [Test]
    public async Task ConcurrentReceiptCreatesExactlyOneConsumerRow()
    {
        var envelope = CreateEnvelope();
        var outcomes = await Task.WhenAll(ReceiveWithRetryAsync(envelope), ReceiveWithRetryAsync(envelope));
        await using var db = CreateContext();
        Assert.That(outcomes.Count(x => x), Is.EqualTo(1));
        Assert.That(await db.Set<InboxMessage>().CountAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task CompetingWorkersCannotClaimSameOutboxRow()
    {
        await SeedPendingAsync(CreateEnvelope());
        var options = ProcessingOptions.From(new MessagingSettings());

        async Task<QueueClaim> ClaimAsync()
        {
            await using var db = CreateContext();
            return await new MessageClaimStore(db).ClaimOutboxAsync(options, CancellationToken.None);
        }

        var claims = await Task.WhenAll(ClaimAsync(), ClaimAsync());
        Assert.That(claims.Count(x => x != null), Is.EqualTo(1));
        await using var check = CreateContext();
        var row = await check.Set<OutboxMessage>().AsNoTracking().SingleAsync();
        Assert.That(row.AttemptCount, Is.EqualTo(1));
        Assert.That(row.LockId, Is.EqualTo(claims.Single(x => x != null).LockId));
    }

    [Test]
    public async Task ExpiredLeaseIsReclaimedAndOldOwnerCannotRenewOrFail()
    {
        await SeedPendingAsync(CreateEnvelope());
        await using var db = CreateContext();
        var options = ProcessingOptions.From(new MessagingSettings());
        var store = new MessageClaimStore(db);
        var first = await store.ClaimOutboxAsync(options, CancellationToken.None);
        await ExpireOutboxAsync(db, first.Id);
        var second = await store.ClaimOutboxAsync(options, CancellationToken.None);

        Assert.That(second.Id, Is.EqualTo(first.Id));
        Assert.That(second.LockId, Is.Not.EqualTo(first.LockId));
        Assert.That(second.AttemptCount, Is.EqualTo(2));
        Assert.That(await store.RenewOutboxAsync(first, 120, CancellationToken.None), Is.Zero);
        Assert.That(await store.FailOutboxAsync(first, new RetryDecision("failed", null), CancellationToken.None), Is.Zero);
        Assert.That(await store.RenewOutboxAsync(second, 120, CancellationToken.None), Is.EqualTo(1));
    }

    [Test]
    public async Task ExhaustedExpiredClaimBecomesDeadLetter()
    {
        await SeedPendingAsync(CreateEnvelope() with { MaxAttempts = 1 });
        await using var db = CreateContext();
        var options = ProcessingOptions.From(new MessagingSettings());
        var store = new MessageClaimStore(db);
        var claim = await store.ClaimOutboxAsync(options, CancellationToken.None);
        await ExpireOutboxAsync(db, claim.Id);
        Assert.That(await store.ClaimOutboxAsync(options, CancellationToken.None), Is.Null);
        await store.RecoverExhaustedAsync(false, true, CancellationToken.None);
        var row = await db.Set<OutboxMessage>().AsNoTracking().SingleAsync();
        Assert.That(row.Status, Is.EqualTo(OutboxStatus.DeadLetter));
        Assert.That(row.LockId, Is.Null);
    }

    [Test]
    public async Task PartitionHeadBlocksHigherPrioritySuccessorUntilPublished()
    {
        var first = await SeedPendingAsync(CreateEnvelope() with { PartitionKey = "customer-1" });
        var second = await SeedPendingAsync(CreateEnvelope() with { PartitionKey = "customer-1", Priority = 100 });
        await using var db = CreateContext();
        var options = ProcessingOptions.From(new MessagingSettings { EnablePartitionOrdering = true });
        var store = new MessageClaimStore(db);
        var claim = await store.ClaimOutboxAsync(options, CancellationToken.None);
        Assert.That(claim.Id, Is.EqualTo(first));
        Assert.That(await store.ClaimOutboxAsync(options, CancellationToken.None), Is.Null);

        Assert.That(await CreateTransport(db).DispatchAsync(claim.Id, claim.LockId, CancellationToken.None), Is.True);
        Assert.That((await store.ClaimOutboxAsync(options, CancellationToken.None)).Id, Is.EqualTo(second));
    }

    [Test]
    public async Task RetryScheduleAndAutomaticRetryFlagControlEligibility()
    {
        await SeedPendingAsync(CreateEnvelope());
        await using var db = CreateContext();
        var options = ProcessingOptions.From(new MessagingSettings());
        var store = new MessageClaimStore(db);
        var claim = await store.ClaimOutboxAsync(options, CancellationToken.None);
        Assert.That(await store.FailOutboxAsync(claim,
            new RetryDecision("temporary_failure", DateTime.UtcNow.AddMinutes(10)), CancellationToken.None), Is.EqualTo(1));
        Assert.That(await store.ClaimOutboxAsync(options, CancellationToken.None), Is.Null);

        var past = DateTime.UtcNow.AddMinutes(-1);
        await db.Set<OutboxMessage>().ExecuteUpdateAsync(s => s.SetProperty(x => x.NextRetryOnUtc, (DateTime?)past));
        Assert.That(await store.ClaimOutboxAsync(options with { AutomaticRetry = false }, CancellationToken.None), Is.Null);
        Assert.That((await store.ClaimOutboxAsync(options, CancellationToken.None)).AttemptCount, Is.EqualTo(2));
    }

    [TestCase("ok", true)]
    [TestCase("fail", false)]
    public async Task HandlerBusinessWritesAndChildOutboxShareInboxTransaction(string payload, bool succeeds)
    {
        var envelope = CreateEnvelope() with
        {
            MessageType = "test.transaction",
            Payload = System.Text.Json.JsonSerializer.Serialize(payload)
        };
        var options = ProcessingOptions.From(new MessagingSettings());

        var services = new ServiceCollection();
        services.AddMessageHandler<string, MessagingTransactionalTestHandler>("test.transaction", 1, "transaction");
        services.AddSingleton<MessageHandlerRegistry>();
        services.AddScoped<InboxHandlerExecutor>();
        services.AddScoped<SmartDbContext>(_ => CreateContext());
        services.AddScoped<IOutboxPublisher, OutboxPublisher>();
        services.AddScoped<MessageClaimStore>();
        services.AddScoped<InboxProcessor>();

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        QueueClaim claim;
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SmartDbContext>();
            var registry = scope.ServiceProvider.GetRequiredService<MessageHandlerRegistry>();
            await new InboxReceiver(db, registry, new InboxStager(db)).ReceiveAsync(envelope, "transaction");
            claim = await scope.ServiceProvider.GetRequiredService<MessageClaimStore>()
                .ClaimInboxAsync(options, CancellationToken.None);
        }

        await using (var scope = provider.CreateAsyncScope())
        {
            var processor = scope.ServiceProvider.GetRequiredService<InboxProcessor>();
            if (succeeds)
            {
                Assert.That(await processor.ProcessAsync(claim, options, CancellationToken.None), Is.True);
            }
            else
            {
                Assert.ThrowsAsync<InvalidOperationException>(async () =>
                    await processor.ProcessAsync(claim, options, CancellationToken.None));
            }
        }

        await using var check = CreateContext();
        var row = await check.Set<InboxMessage>().AsNoTracking().SingleAsync();
        Assert.That(row.Status, Is.EqualTo(succeeds ? InboxStatus.Processed : InboxStatus.Processing));
        Assert.That(await check.Set<MessagingTestRecord>().CountAsync(), Is.EqualTo(succeeds ? 1 : 0));
        Assert.That(await check.Set<OutboxMessage>().CountAsync(), Is.EqualTo(succeeds ? 1 : 0));
    }

    [Test]
    public async Task ManualRetryPreservesEnvelopeAndExtendsExhaustedBudget()
    {
        var envelope = CreateEnvelope() with { MaxAttempts = 1 };
        await using var db = CreateContext();
        await CreateReceiver(db).ReceiveAsync(envelope, "erp");
        var options = ProcessingOptions.From(new MessagingSettings());
        var store = new MessageClaimStore(db);
        var claim = await store.ClaimInboxAsync(options, CancellationToken.None);
        await store.FailInboxAsync(claim, new RetryDecision("failed", null), CancellationToken.None);

        Assert.That(await new MessageAdminActions(db).ChangeAsync(true, true,
            new[] { claim.Id, claim.Id }, 42, "Operator verified failure", CancellationToken.None), Is.EqualTo(1));
        db.ChangeTracker.Clear();
        var row = await db.Set<InboxMessage>().AsNoTracking().SingleAsync();
        Assert.That(row.AttemptCount, Is.EqualTo(1));
        Assert.That(row.MaxAttempts, Is.EqualTo(1));
        Assert.That(row.ManualAttemptsGranted, Is.EqualTo(1));
        Assert.That(InboxMessageIdentity.Matches(row, envelope), Is.True);
        Assert.That(await CreateReceiver(db).ReceiveAsync(envelope, "erp"), Is.False);
        var next = await store.ClaimInboxAsync(options, CancellationToken.None);
        Assert.That(next.AttemptCount, Is.EqualTo(2));
        Assert.That(next.MaxAttempts, Is.EqualTo(2));

        var entries = await db.Set<MessageHistory>().AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        Assert.That(entries.Select(x => x.Action), Is.EqualTo(new[] { "attempt", "manual_retry", "attempt" }));
        Assert.That(entries[0].Outcome, Is.EqualTo("deadletter"));
        Assert.That(entries[1].ActorCustomerId, Is.EqualTo(42));
        Assert.That(entries[1].Reason, Is.EqualTo("Operator verified failure"));
        Assert.That(entries[2].AttemptNumber, Is.EqualTo(2));
    }

    [Test]
    public async Task CancelSkipsProcessingAndSuccessfulMessages()
    {
        var pendingId = await SeedPendingAsync(CreateEnvelope());
        var activeId = await SeedPendingAsync(CreateEnvelope() with { Priority = 10 });
        var completedId = await SeedPendingAsync(CreateEnvelope());
        await using var db = CreateContext();
        var options = ProcessingOptions.From(new MessagingSettings());
        var claim = await new MessageClaimStore(db).ClaimOutboxAsync(options, CancellationToken.None);
        Assert.That(claim.Id, Is.EqualTo(activeId));
        await db.Set<OutboxMessage>().Where(x => x.Id == completedId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, OutboxStatus.Published));

        int changed = await new MessageAdminActions(db).ChangeAsync(false, false,
            new[] { pendingId, activeId, completedId }, 42, "Cancel pending only", CancellationToken.None);
        Assert.That(changed, Is.EqualTo(1));
        var rows = await db.Set<OutboxMessage>().AsNoTracking().ToDictionaryAsync(x => x.Id);
        Assert.That(rows[pendingId].Status, Is.EqualTo(OutboxStatus.Cancelled));
        Assert.That(rows[activeId].Status, Is.EqualTo(OutboxStatus.Processing));
        Assert.That(rows[completedId].Status, Is.EqualTo(OutboxStatus.Published));
        Assert.That(await db.Set<MessageHistory>().CountAsync(x => x.Action == "manual_cancel"), Is.EqualTo(1));
    }

    [Test]
    public async Task ReclaimClosesAbandonedAttemptAndDeliveryClosesNewAttempt()
    {
        await SeedPendingAsync(CreateEnvelope());
        await using var db = CreateContext();
        var options = ProcessingOptions.From(new MessagingSettings());
        var store = new MessageClaimStore(db);
        var first = await store.ClaimOutboxAsync(options, CancellationToken.None);
        await ExpireOutboxAsync(db, first.Id);
        var next = await store.ClaimOutboxAsync(options, CancellationToken.None);
        Assert.That(await CreateTransport(db).DispatchAsync(next.Id, next.LockId, CancellationToken.None), Is.True);

        var history = await db.Set<MessageHistory>().AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        Assert.That(history.Select(x => x.Outcome), Is.EqualTo(new[] { "expired", "published" }));
        Assert.That(history.All(x => x.FinishedOnUtc.HasValue), Is.True);
    }

    [Test]
    public async Task AdminQueriesFilterByCorrelationAndProjectOnlyMetadata()
    {
        var correlation = Guid.NewGuid();
        await SeedPendingAsync(CreateEnvelope() with { CorrelationId = correlation, Payload = "{\"secret\":\"not-for-admin\"}" });
        await SeedPendingAsync(CreateEnvelope());
        await using var db = CreateContext();
        var service = new MessageAdminQueries(db);
        var rows = await service.Filter(false, false, new BonakMarket.Messaging.Models.MessageFilterModel
        {
            CorrelationId = correlation
        }).ToListAsync();
        Assert.That(rows.Count, Is.EqualTo(1));
        Assert.That(System.Text.Json.JsonSerializer.Serialize(rows), Does.Not.Contain("not-for-admin"));
        Assert.That((await service.DashboardAsync(new MessagingSettings(),CancellationToken.None)).OutboxWaiting, Is.EqualTo(2));
    }

    [Test]
    public async Task GivenCompletedMessage_WhenContentIsRedacted_ThenDuplicateCannotCreateAnotherInboxRow()
    {
        var envelope = CreateEnvelope() with { Payload = "{\"private\":\"sample\"}", Headers = "{\"trace\":\"1\"}" };
        await using var db = CreateContext();
        await CreateReceiver(db).ReceiveAsync(envelope, "erp");
        var old = DateTime.UtcNow.AddDays(-40);
        await db.Set<InboxMessage>().ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Status, InboxStatus.Processed)
            .SetProperty(x => x.ProcessedOnUtc, (DateTime?)old));

        var retention = new MessageRetentionService(db);
        var result = await retention.RunAsync(new MessagingSettings(), CancellationToken.None);
        Assert.That(result.InboxRedacted, Is.EqualTo(1));
        var row = await db.Set<InboxMessage>().AsNoTracking().SingleAsync();
        Assert.That(row.Payload, Is.EqualTo("{}"));
        Assert.That(row.Headers, Is.Null);
        Assert.That(row.ContentFingerprint, Has.Length.EqualTo(64));
        Assert.That(row.RedactedOnUtc, Is.Not.Null);
        Assert.That(await CreateReceiver(db).ReceiveAsync(envelope, "erp"), Is.False);
        Assert.ThrowsAsync<MessageRoutingException>(async () =>
            await CreateReceiver(db).ReceiveAsync(envelope with { Payload = "{}" }, "erp"));
        Assert.That(await db.Set<InboxMessage>().CountAsync(), Is.EqualTo(1));
        Assert.That((await retention.RunAsync(new MessagingSettings(), CancellationToken.None)).InboxRedacted, Is.Zero);
    }

    [Test]
    public async Task GivenOldAndUnresolvedMessages_WhenCleanupRuns_ThenOnlyEligibleTerminalRowsAreRedacted()
    {
        int published = await SeedPendingAsync(CreateEnvelope());
        int pending = await SeedPendingAsync(CreateEnvelope());
        int deadLetter = await SeedPendingAsync(CreateEnvelope());
        int recent = await SeedPendingAsync(CreateEnvelope());
        int review = await SeedPendingAsync(CreateEnvelope());
        int cancelled = await SeedPendingAsync(CreateEnvelope());

        await using var db = CreateContext();
        var old = DateTime.UtcNow.AddDays(-100);
        await db.Set<OutboxMessage>().Where(x => x.Id == published || x.Id == recent)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, OutboxStatus.Published)
                .SetProperty(x => x.PublishedOnUtc, x => x.Id == published ? (DateTime?)old : DateTime.UtcNow));
        await db.Set<OutboxMessage>().Where(x => x.Id == deadLetter)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, OutboxStatus.DeadLetter));
        await db.Set<OutboxMessage>().Where(x => x.Id == review)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, OutboxStatus.RequiresReview));
        await db.Set<OutboxMessage>().Where(x => x.Id == cancelled)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, OutboxStatus.Cancelled)
                .SetProperty(x => x.CancelledOnUtc, (DateTime?)old));

        var service = new MessageRetentionService(db);
        Assert.That((await service.RunAsync(new MessagingSettings { CleanupEnabled = false }, CancellationToken.None)).OutboxRedacted, Is.Zero);
        Assert.That((await service.RunAsync(new MessagingSettings { CleanupBatchSize = 1 }, CancellationToken.None)).OutboxRedacted, Is.EqualTo(1));
        Assert.That((await service.RunAsync(new MessagingSettings(), CancellationToken.None)).OutboxRedacted, Is.EqualTo(1));
        var rows = await db.Set<OutboxMessage>().AsNoTracking().ToDictionaryAsync(x => x.Id);
        Assert.That(rows[published].RedactedOnUtc, Is.Not.Null);
        Assert.That(rows[cancelled].RedactedOnUtc, Is.Not.Null);
        Assert.That(rows[pending].RedactedOnUtc, Is.Null);
        Assert.That(rows[deadLetter].RedactedOnUtc, Is.Null);
        Assert.That(rows[review].RedactedOnUtc, Is.Null);
        Assert.That(rows[recent].RedactedOnUtc, Is.Null);
        Assert.That(await db.Set<OutboxMessage>().CountAsync(), Is.EqualTo(6));
        Assert.That(await new MessageAdminActions(db).ChangeAsync(false, true, new[] { published, cancelled }, 42, "Verify terminal guard", CancellationToken.None), Is.Zero);
    }

    [Test]
    public async Task GivenExpiredHistory_WhenCleanupRuns_ThenOperatorAuditAndUnresolvedAttemptsSurvive()
    {
        int published = await SeedPendingAsync(CreateEnvelope());
        int pending = await SeedPendingAsync(CreateEnvelope());

        await using var db = CreateContext();
        var old = DateTime.UtcNow.AddDays(-100);
        await db.Set<OutboxMessage>().Where(x => x.Id == published)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, OutboxStatus.Published)
                .SetProperty(x => x.PublishedOnUtc, (DateTime?)old));
        db.Set<MessageHistory>().AddRange(
            new MessageHistory { MessageRowId = published, Action = "attempt", Outcome = "published", StartedOnUtc = old, FinishedOnUtc = old },
            new MessageHistory { MessageRowId = published, Action = "manual_retry", Outcome = "accepted", StartedOnUtc = old, FinishedOnUtc = old, ActorCustomerId = 42 },
            new MessageHistory { MessageRowId = pending, Action = "attempt", Outcome = "retry", StartedOnUtc = old, FinishedOnUtc = old });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var result = await new MessageRetentionService(db).RunAsync(new MessagingSettings(), CancellationToken.None);
        Assert.That(result.HistoryDeleted, Is.EqualTo(1));
        var entries = await db.Set<MessageHistory>().AsNoTracking().ToListAsync();
        Assert.That(entries.Count, Is.EqualTo(2));
        Assert.That(entries.Any(x => x.ActorCustomerId == 42), Is.True);
        Assert.That(entries.Any(x => x.MessageRowId == pending), Is.True);
    }

    [Test]
    public async Task DashboardDueCountRespectsPartitionOrderingRetryAndPause()
    {
        await SeedPendingAsync(CreateEnvelope() with { PartitionKey = "order:42" });
        await SeedPendingAsync(CreateEnvelope() with { PartitionKey = "order:42" });
        int retry = await SeedPendingAsync(CreateEnvelope());
        await using var db = CreateContext();
        await db.Set<OutboxMessage>().Where(x => x.Id == retry).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Status, OutboxStatus.RetryScheduled)
            .SetProperty(x => x.NextRetryOnUtc, (DateTime?)DateTime.UtcNow.AddMinutes(-1)));

        var queries = new MessageAdminQueries(db);
        var settings = new MessagingSettings { EnablePartitionOrdering = true, EnableAutomaticRetry = true };
        Assert.That(await queries.CountDueAsync(ProcessingOptions.From(settings), CancellationToken.None), Is.EqualTo(2));
        settings.EnableAutomaticRetry = false;
        Assert.That(await queries.CountDueAsync(ProcessingOptions.From(settings), CancellationToken.None), Is.EqualTo(1));
        settings.EnablePartitionOrdering = false;
        Assert.That(await queries.CountDueAsync(ProcessingOptions.From(settings), CancellationToken.None), Is.EqualTo(2));
        settings.OutboxProcessingEnabled = false;
        Assert.That(await queries.CountDueAsync(ProcessingOptions.From(settings), CancellationToken.None), Is.Zero);
    }

    [Test]
    public async Task SmsHistoryNeverFlushesCallerBusinessChanges()
    {
        await using var caller = CreateContext();
        caller.Set<MessagingTestRecord>().Add(new MessagingTestRecord { Name = "not-committed" });
        var factory = new Mock<IDbContextFactory<SmartDbContext>>();
        factory.Setup(x => x.CreateDbContextAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => (SmartDbContext)CreateContext());
        var history = new SmsHistoryStore(caller, factory.Object, NullLogger<SmsHistoryStore>.Instance,
            new OtpHistoryProtection(new EphemeralDataProtectionProvider()));
        var message = await history.BeginAsync(new SmsSendRequest("+989123456789", "sample", SmsMessageKind.General),
            new SmsGatewaySettings { HistoryEnabled = true }, CancellationToken.None);
        Assert.That(message, Is.Not.Null);
        await history.RecordAttemptAsync(message, "Mock", "FreeText", "Accepted", "receipt", null,
            DateTime.UtcNow, 1, CancellationToken.None);

        await using var check = CreateContext();
        Assert.That(await check.Set<MessagingTestRecord>().CountAsync(), Is.Zero);
        Assert.That(caller.ChangeTracker.HasChanges(), Is.True);
        Assert.That(await check.Set<SmsMessage>().CountAsync(x => x.Id == message.Id &&
            x.Status == "Accepted" && x.AttemptCount == 1), Is.EqualTo(1));
        Assert.That(await check.Set<SmsSendAttempt>().CountAsync(x => x.SmsMessageId == message.Id), Is.EqualTo(1));
    }

    [Test]
    public async Task ExternalSmsFencePreventsAutomaticAndManualRetryAfterCrash()
    {
        await using (var seed = CreateContext())
        {
            new OutboxPublisher(seed).Enqueue(CreateEnvelope(), MessageDestinations.OrderSms);
            await seed.SaveChangesAsync();
        }

        QueueClaim claim;
        await using (var db = CreateContext())
        {
            claim = await new MessageClaimStore(db).ClaimOutboxAsync(
                ProcessingOptions.From(new MessagingSettings()), CancellationToken.None);
            Assert.That(await new OrderSmsDispatchFence(db).BeginAsync(claim.Id, claim.LockId,
                CancellationToken.None), Is.True);
        }

        await using var check = CreateContext();
        await ExpireOutboxAsync(check, claim.Id);
        Assert.That(await QueueQueries.DueOutbox(check, false).AnyAsync(), Is.False);
        Assert.That(await new MessageAdminActions(check).ChangeAsync(false, true, [claim.Id], 42,
            "Do not resend uncertain SMS", CancellationToken.None), Is.Zero);
        Assert.That(await new OrderSmsDispatchFence(check).BeginAsync(claim.Id, claim.LockId,
            CancellationToken.None), Is.False);
        Assert.That(await new OrderSmsDispatchFence(check).AcceptAsync(claim.Id, Guid.NewGuid(),
            CancellationToken.None), Is.False);
        Assert.That(await check.Set<OutboxMessage>().Where(x => x.Id == claim.Id)
            .Select(x => x.Status).SingleAsync(), Is.EqualTo(OutboxStatus.RequiresReview));
        Assert.That(await check.Set<MessageHistory>().Where(x => x.LockId == claim.LockId)
            .Select(x => x.Outcome).SingleAsync(), Is.EqualTo(OrderSmsDispatchFence.ReviewOutcome));
    }

    [Test]
    public async Task ExternalSmsFenceRecordsAcceptanceWithoutClaimingDelivery()
    {
        await using (var seed = CreateContext())
        {
            new OutboxPublisher(seed).Enqueue(CreateEnvelope(), MessageDestinations.OrderSms);
            await seed.SaveChangesAsync();
        }

        await using var db = CreateContext();
        var claim = await new MessageClaimStore(db).ClaimOutboxAsync(
            ProcessingOptions.From(new MessagingSettings()), CancellationToken.None);
        var fence = new OrderSmsDispatchFence(db);
        Assert.That(await fence.BeginAsync(claim.Id, claim.LockId, CancellationToken.None), Is.True);
        Assert.That(await fence.AcceptAsync(claim.Id, claim.LockId, CancellationToken.None), Is.True);
        Assert.That(await fence.AcceptAsync(claim.Id, claim.LockId, CancellationToken.None), Is.False);
        Assert.That(await db.Set<OutboxMessage>().Where(x => x.Id == claim.Id)
            .Select(x => x.Status).SingleAsync(), Is.EqualTo(OutboxStatus.Published));
        Assert.That(await db.Set<MessageHistory>().Where(x => x.LockId == claim.LockId)
            .Select(x => x.Outcome).SingleAsync(), Is.EqualTo("sms_accepted"));
    }

    [Test]
    public async Task OrderSmsIntentUsesCallerContextAndRollsBackWithBusinessSave()
    {
        await using (var db = CreateContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            var order = new Order { OrderGuid = Guid.NewGuid(), CustomerId = 42, StoreId = 1 };
            var stager = new OrderSmsNotificationStager();
            stager.Stage(db, order, CustomerNotificationKind.OrderPlaced, false);
            stager.Stage(db, order, CustomerNotificationKind.OrderPlaced, false);
            db.Set<MessagingTestRecord>().Add(new MessagingTestRecord { Name = "order" });
            await db.SaveChangesAsync();
            Assert.That(await db.Set<OutboxMessage>().CountAsync(), Is.EqualTo(1));
            await transaction.RollbackAsync();
        }

        await using var check = CreateContext();
        Assert.That(await check.Set<OutboxMessage>().CountAsync(), Is.Zero);
        Assert.That(await check.Set<MessagingTestRecord>().CountAsync(), Is.Zero);
    }

    [Test]
    public async Task DuplicateOrderSmsIntentsProduceOneCanonicalDelivery()
    {
        var intent = new OrderSmsIntent(Guid.NewGuid(), 42, 1, CustomerNotificationKind.OrderPlaced, true, DateTime.UtcNow);
        await using (var db = CreateContext())
        {
            var handler = new OrderSmsIntentHandler(db, new OutboxPublisher(db));
            await handler.HandleAsync(intent, intent.Envelope(false, Guid.NewGuid()), CancellationToken.None);
            await db.SaveChangesAsync();
        }

        await using (var db = CreateContext())
        {
            var handler = new OrderSmsIntentHandler(db, new OutboxPublisher(db));
            var duplicate = intent with { OccurredOnUtc = DateTime.UtcNow };
            await handler.HandleAsync(duplicate, duplicate.Envelope(false, Guid.NewGuid()), CancellationToken.None);
            await db.SaveChangesAsync();
        }

        await using var check = CreateContext();
        var row = await check.Set<OutboxMessage>().AsNoTracking().SingleAsync();
        Assert.That(row.MessageId, Is.EqualTo(intent.DeliveryId()));
        Assert.That(row.Destination, Is.EqualTo(MessageDestinations.OrderSms));
        Assert.That(row.Status, Is.EqualTo(OutboxStatus.Pending));
    }

    private async Task<int> SeedPendingAsync(MessageEnvelope envelope)
    {
        await using var db = CreateContext();
        new OutboxPublisher(db).Enqueue(envelope, MessageDestinations.Local);
        await db.SaveChangesAsync();
        return await db.Set<OutboxMessage>().Where(x => x.MessageId == envelope.MessageId).Select(x => x.Id).SingleAsync();
    }

    private static async Task ExpireOutboxAsync(MessagingSqlTestContext db, int id)
    {
        var past = DateTime.UtcNow.AddMinutes(-1);
        await db.Set<OutboxMessage>().Where(x => x.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LockedUntilUtc, (DateTime?)past));
    }

    private async Task<bool> ReceiveWithRetryAsync(MessageEnvelope envelope)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var db = CreateContext();
                return await CreateReceiver(db).ReceiveAsync(envelope, "erp");
            }
            catch (Exception ex) when (attempt < 5 && IsRetryableConflict(ex))
            {
                await Task.Delay(20 * attempt);
            }
        }
    }

    private static bool IsRetryableConflict(Exception ex)
    {
        var sql = ex as SqlException ?? ex.InnerException as SqlException;
        return sql != null && sql.Number is 1205 or 2601 or 2627;
    }

    private async Task<(int Id, Guid LockId)> SeedClaimAsync(MessageEnvelope envelope)
    {
        await using var db = CreateContext();
        new OutboxPublisher(db).Enqueue(envelope, MessageDestinations.Local);
        await db.SaveChangesAsync();
        var id = await db.Set<OutboxMessage>().Select(x => x.Id).SingleAsync();
        var lockId = Guid.NewGuid();
        var until = DateTime.UtcNow.AddMinutes(5);
        await db.Set<OutboxMessage>().Where(x => x.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Status, OutboxStatus.Processing)
            .SetProperty(x => x.LockId, (Guid?)lockId)
            .SetProperty(x => x.LockedUntilUtc, (DateTime?)until)
            .SetProperty(x => x.AttemptCount, 1));
        return (id, lockId);
    }

    private static MessageEnvelope CreateEnvelope() => new()
    {
        MessageId = Guid.NewGuid(),
        MessageType = "test.message",
        Payload = "{}",
        Source = "tests",
        AvailableOnUtc = DateTime.UtcNow
    };

    private static MessageHandlerRegistry CreateRegistry() => new(new[]
    {
        new MessageHandlerRegistration("test.message", 1, "erp"),
        new MessageHandlerRegistration("test.message", 1, "notification")
    });

    private static InboxReceiver CreateReceiver(MessagingSqlTestContext db) =>
        new(db, CreateRegistry(), new InboxStager(db));

    private static LocalMessageTransport CreateTransport(MessagingSqlTestContext db) =>
        new(db, CreateRegistry(), new InboxStager(db));

    private MessagingSqlTestContext CreateContext() => new(
        new DbContextOptionsBuilder<MessagingSqlTestContext>().UseSqlServer(_connectionString).Options);

    private async Task DeleteDatabaseAsync()
    {
        if (_connectionString == null)
        {
            return;
        }

        var builder = new SqlConnectionStringBuilder(_connectionString);
        if (!builder.InitialCatalog.StartsWith("BonakMarketMessagingTests_", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Refusing to delete a non-test database.");
        }

        await using var db = CreateContext();
        await db.Database.EnsureDeletedAsync();
        _connectionString = null;
    }
}
