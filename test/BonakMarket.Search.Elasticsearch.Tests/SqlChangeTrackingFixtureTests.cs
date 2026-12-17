using System;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;
using NUnit.Framework;

namespace BonakMarket.Search.Elasticsearch.Tests;

// Explicitly opt-in, disposable database only. Never uses the application DB.
[TestFixture]
[Category("Integration")]
public sealed class SqlChangeTrackingFixtureTests
{
    [Test]
    public async Task SameVersionPagesAndDeferredMaskCarryoverUseRealSqlServer()
    {
        string connectionString = Environment.GetEnvironmentVariable("BONAKMARKET_SEARCH_TEST_SQL");
        if (string.IsNullOrWhiteSpace(connectionString) ||
            Environment.GetEnvironmentVariable("BONAKMARKET_SEARCH_TEST_SQL_ALLOW_MUTATIONS") != "true")
            Assert.Ignore("A dedicated opt-in SQL fixture database is required.");

        var builder = new SqlConnectionStringBuilder(connectionString);
        Assert.That(builder.InitialCatalog, Does.StartWith("BonakSearchTest_").IgnoreCase,
            "The database must be a dedicated search test database.");

        await using var connection = new SqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        Assert.That(connection.Database, Is.EqualTo(builder.InitialCatalog).IgnoreCase);

        await using (var preflight = connection.CreateCommand())
        {
            preflight.CommandText = """
                SELECT COUNT(*) FROM sys.databases d
                JOIN sys.change_tracking_databases c ON c.database_id = d.database_id
                WHERE d.database_id = DB_ID() AND d.snapshot_isolation_state = 1
                """;
            Assert.That((int)await preflight.ExecuteScalarAsync(), Is.EqualTo(1),
                "Enable snapshot isolation and change tracking on the disposable database first.");
        }

        string table = "[dbo].[SearchCtFixture_" + Guid.NewGuid().ToString("N") + "]";
        var descriptor = new CaptureSourceTable(CaptureSourceKind.Product, table, table, "[Id]");
        bool created = false;
        try
        {
            await ExecuteAsync(connection, $"CREATE TABLE {table} (Id int NOT NULL PRIMARY KEY, Name nvarchar(40) NOT NULL, Price int NOT NULL)");
            created = true;
            await ExecuteAsync(connection, $"ALTER TABLE {table} ENABLE CHANGE_TRACKING WITH (TRACK_COLUMNS_UPDATED = ON)");
            await ExecuteAsync(connection, $"INSERT INTO {table}(Id, Name, Price) VALUES (1201, N'old', 1)");
            long lower = await VersionAsync(connection);

            await using (var import = (SqlTransaction)await connection.BeginTransactionAsync())
            {
                await using var command = connection.CreateCommand();
                command.Transaction = import;
                command.CommandTimeout = 30;
                command.CommandText = $"""
                    ;WITH n AS (SELECT 1 AS Id UNION ALL SELECT Id + 1 FROM n WHERE Id < 1200)
                    INSERT INTO {table}(Id, Name, Price) SELECT Id, N'fixture', 1 FROM n OPTION (MAXRECURSION 0);
                    UPDATE {table} SET Name = N'new' WHERE Id = 1201;
                    """;
                await command.ExecuteNonQueryAsync();
                await import.CommitAsync();
            }
            long upper = await VersionAsync(connection);
            Assert.That(upper, Is.GreaterThan(lower));

            var first = await PageAsync(connection, descriptor, lower, upper, lower, 0, true);
            Assert.That(first.Length, Is.EqualTo(500));
            Assert.That(first.All(x => x.Version == upper && x.AffectsProjection), Is.True);

            // The row with the earlier indexed-name change moves beyond U
            // because of a later price-only update. It must not be lost.
            await ExecuteAsync(connection, $"UPDATE {table} SET Price = 2 WHERE Id = 1201");
            long live = await VersionAsync(connection);
            var second = await PageAsync(connection, descriptor, lower, upper, first[^1].Version, first[^1].RowId, true);
            var third = await PageAsync(connection, descriptor, lower, upper, second[^1].Version, second[^1].RowId, true);
            Assert.That(second.Length, Is.EqualTo(500));
            Assert.That(third.Length, Is.EqualTo(200));
            Assert.That(first.Concat(second).Concat(third).Select(x => x.RowId), Is.EqualTo(Enumerable.Range(1, 1200)));

            // Relative to U the mask contains only the price column. Production
            // deliberately disables mask filtering until catch-up is complete.
            var naive = await PageAsync(connection, descriptor, upper, live, upper, 0, true);
            Assert.That(naive.Length, Is.EqualTo(1));
            Assert.That(naive[0].RowId, Is.EqualTo(1201));
            Assert.That(naive[0].AffectsProjection, Is.False);

            var checkpoint = new SearchCaptureCheckpoint { CapturedThroughVersion = upper, BootstrapComplete = true };
            CaptureProductMaskPolicy.RecordCompletedWindow(checkpoint, live);
            Assert.That(checkpoint.ProductColumnMaskSafe, Is.False);
            var safe = await PageAsync(connection, descriptor, upper, live, upper, 0, checkpoint.ProductColumnMaskSafe);
            Assert.That(safe.Length, Is.EqualTo(1));
            Assert.That(safe[0].AffectsProjection, Is.True);

            await ExecuteAsync(connection, $"DELETE FROM {table} WHERE Id = 1201");
            long deleted = await VersionAsync(connection);
            var deletion = await PageAsync(connection, descriptor, live, deleted, live, 0, true);
            Assert.That(deletion.Single().Operation, Is.EqualTo("D"));
            Assert.That(deletion.Single().AffectsProjection, Is.True);
        }
        finally
        {
            // Only drop the exact unique fixture created and acknowledged above.
            if (created)
                await ExecuteAsync(connection, $"DROP TABLE {table}");
        }
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 30;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> VersionAsync(SqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CHANGE_TRACKING_CURRENT_VERSION()";
        return (long)await command.ExecuteScalarAsync();
    }

    private static async Task<CaptureSourceChange[]> PageAsync(SqlConnection connection, CaptureSourceTable table,
        long lower, long upper, long version, int id, bool mask)
    {
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Snapshot);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandTimeout = 30;
        var rows = await CaptureSourceReader.ReadPageAsync(command, table, lower, upper, version, id,
            mask ? new[] { "Name" } : null, CancellationToken.None);
        await transaction.CommitAsync();
        return rows;
    }
}
