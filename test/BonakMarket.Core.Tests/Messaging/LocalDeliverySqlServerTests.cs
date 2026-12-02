using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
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
