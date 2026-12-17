using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using BonakMarket.Core.Data;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;

// CT requires SQL Server-specific read-only functions. EF still owns connections
// and transactions; only trusted model-derived identifiers enter SQL text.
internal sealed class CaptureSourceReader(SmartDbContext db)
{
    internal const int PageSize = 500;
    private const int CommandTimeoutSeconds = 10;

    internal async Task<CaptureSourceSnapshot> ProbeAsync(CancellationToken ct)
    {
        var tables = CaptureSourceModel.GetTables(db);
        await using var command = CreateCommand();
        string values = string.Join(", ", tables.Select((table, i) =>
        {
            AddParameter(command, "@name" + i, table.QualifiedName);
            AddParameter(command, "@ef" + i, table.EfName);
            AddParameter(command, "@key" + i, table.KeyColumn);
            return $"({i}, @name{i}, @ef{i}, @key{i})";
        }));
        command.CommandText = $"""
            SELECT s.Kind, o.object_id, t.begin_version,
                   CHANGE_TRACKING_MIN_VALID_VERSION(o.object_id),
                   CHANGE_TRACKING_CURRENT_VERSION(),
                   d.snapshot_isolation_state,
                   HAS_PERMS_BY_NAME(s.QualifiedName, 'OBJECT', 'VIEW CHANGE TRACKING'),
                   HAS_PERMS_BY_NAME(s.QualifiedName, 'OBJECT', 'SELECT'), t.is_track_columns_updated_on,
                   k.KeyCount,
                   CASE WHEN k.KeyName = s.KeyColumn AND k.KeyType = 56 AND k.KeyNullable = 0
                        THEN 1 ELSE 0 END
            FROM (VALUES {values}) s(Kind, QualifiedName, EfName, KeyColumn)
            LEFT JOIN sys.objects o ON o.object_id = OBJECT_ID(s.QualifiedName, 'U')
                AND o.object_id = OBJECT_ID(s.EfName, 'U')
            LEFT JOIN sys.change_tracking_tables t ON t.object_id = o.object_id
            OUTER APPLY (
                SELECT COUNT(*) AS KeyCount, MAX(QUOTENAME(c.name)) AS KeyName,
                       MAX(CONVERT(int, c.system_type_id)) AS KeyType,
                       MAX(CONVERT(int, c.is_nullable)) AS KeyNullable
                FROM sys.indexes i
                JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
                    AND ic.key_ordinal > 0
                JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                WHERE i.object_id = o.object_id AND i.is_primary_key = 1
            ) k
            CROSS JOIN sys.databases d
            WHERE d.database_id = DB_ID()
            ORDER BY s.Kind
            """;
        await using var reader = await command.ExecuteReaderAsync(ct);
        var signature = new StringBuilder("capture-v1");
        long? current = null;
        long minimum = 0;
        int index = 0;
        while (await reader.ReadAsync(ct))
        {
            if (index >= tables.Length || reader.GetInt32(0) != index ||
                Enumerable.Range(1, 10).Any(reader.IsDBNull) ||
                reader.GetByte(5) != 1 || reader.GetInt32(6) != 1 || reader.GetInt32(7) != 1 ||
                reader.GetInt32(9) != 1 || reader.GetInt32(10) != 1)
                return null;

            long version = reader.GetInt64(4);
            long min = reader.GetInt64(3);
            long begin = reader.GetInt64(2);
            if (version < 0 || min < 0 || begin < 0 || min > version ||
                begin > version || (current.HasValue && current.Value != version))
                return null;

            current = version;
            minimum = Math.Max(minimum, min);
            signature.Append('|').Append(tables[index].QualifiedName).Append('|')
                .Append(tables[index].KeyColumn).Append('|').Append(reader.GetInt32(1))
                .Append('|').Append(begin);
            // Preserve legacy signatures when Product column tracking is off.
            // A change to its tracking mode/field mapping requires a fresh epoch.
            if (index == (int)CaptureSourceKind.Product && reader.GetBoolean(8))
            {
                signature.Append("|product-columns-on");
                var columns = CaptureSourceModel.GetProductProjectionColumns(db);
                if (columns != null)
                    foreach (var column in columns)
                        signature.Append('|').Append(column.Length).Append(':').Append(column);
            }
            index++;
        }

        if (index != tables.Length || !current.HasValue)
            return null;
        return new(current.Value, minimum,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(signature.ToString()))));
    }

    internal async Task<CaptureSourceChange[]> ReadChangesAsync(CaptureSourceTable table,
        long afterVersion, long throughVersion, long cursorVersion, int cursorRowId, bool allowProductColumnMask, CancellationToken ct)
    {
        await using var command = CreateCommand();
        var columns = allowProductColumnMask && table.Kind == CaptureSourceKind.Product
            ? CaptureSourceModel.GetProductProjectionColumns(db) : null;
        return await ReadPageAsync(command, table, afterVersion, throughVersion, cursorVersion, cursorRowId, columns, ct);
    }

    // Shared by the runtime and a dedicated real SQL Server fixture. The
    // table/column descriptors must originate from the trusted native model
    // (or the isolated test fixture), never request data.
    internal static async Task<CaptureSourceChange[]> ReadPageAsync(DbCommand command, CaptureSourceTable table,
        long afterVersion, long throughVersion, long cursorVersion, int cursorRowId, string[] projectionColumns, CancellationToken ct)
    {
        if (command.Transaction == null || command.Connection == null || command.Parameters.Count != 0)
            throw new InvalidOperationException("The capture page requires a fresh transactional command.");
        ArgumentOutOfRangeException.ThrowIfNegative(afterVersion);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(throughVersion, afterVersion);
        if (cursorVersion < afterVersion || cursorVersion > throughVersion ||
            (cursorVersion == afterVersion ? cursorRowId != 0 : cursorRowId <= 0))
            throw new ArgumentException("The capture page cursor is invalid.");
        AddParameter(command, "@after", afterVersion);
        AddParameter(command, "@limit", PageSize);
        AddParameter(command, "@through", throughVersion);
        AddParameter(command, "@cursorVersion", cursorVersion);
        AddParameter(command, "@cursorId", cursorRowId);
        string projectionFlag = "CAST(1 AS bit)";
        if (table.Kind == CaptureSourceKind.Product && projectionColumns is { Length: > 0 } columns)
        {
            AddParameter(command, "@table", table.QualifiedName);
            var predicates = columns.Select((column, i) =>
            {
                string parameter = "@column" + i;
                AddParameter(command, parameter, column);
                string columnId = $"COLUMNPROPERTY(OBJECT_ID(@table, 'U'), {parameter}, 'ColumnId')";
                return $"({columnId} > 0 AND COLUMNPROPERTY(OBJECT_ID(@table, 'U'), {parameter}, 'IsComputed') = 0 AND " +
                    $"CHANGE_TRACKING_IS_COLUMN_IN_MASK({columnId}, c.SYS_CHANGE_COLUMNS) = 0)";
            });
            // No null masks, inserts, deletes, computed/unmapped fields or unknown
            // metadata qualify. SQL evaluates the native mask, not C# bit offsets.
            projectionFlag = "CASE WHEN c.SYS_CHANGE_OPERATION = 'U' AND c.SYS_CHANGE_COLUMNS IS NOT NULL " +
                "AND EXISTS (SELECT 1 FROM sys.change_tracking_tables WHERE object_id = OBJECT_ID(@table, 'U') " +
                "AND is_track_columns_updated_on = 1) AND " + string.Join(" AND ", predicates) +
                " THEN CAST(0 AS bit) ELSE CAST(1 AS bit) END";
        }

        // CHANGETABLE coalesces by key. A row whose latest change moves above
        // the fixed upper boundary is deferred to the next complete window.
        command.CommandText = $"""
            SELECT TOP (@limit) c.{table.KeyColumn}, c.SYS_CHANGE_VERSION, c.SYS_CHANGE_OPERATION, {projectionFlag}
            FROM CHANGETABLE(CHANGES {table.QualifiedName}, @after) AS c
            WHERE c.SYS_CHANGE_VERSION <= @through
                AND (c.SYS_CHANGE_VERSION > @cursorVersion OR
                    (c.SYS_CHANGE_VERSION = @cursorVersion AND c.{table.KeyColumn} > @cursorId))
            ORDER BY c.SYS_CHANGE_VERSION, c.{table.KeyColumn}
            """;
        var rows = new List<CaptureSourceChange>(PageSize);
        long previousVersion = cursorVersion;
        int previousId = cursorRowId;
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            int id = reader.GetInt32(0);
            long version = reader.GetInt64(1);
            string operation = reader.GetString(2);
            if (id <= 0 || version <= afterVersion || version > throughVersion ||
                version < previousVersion || (version == previousVersion && id <= previousId) ||
                operation is not ("I" or "U" or "D"))
                throw new InvalidOperationException("The change tracking page is invalid.");
            rows.Add(new(id, version, operation, reader.GetBoolean(3)));
            previousVersion = version;
            previousId = id;
        }
        return rows.ToArray();
    }

    private DbCommand CreateCommand()
    {
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" ||
            db.Database.CurrentTransaction == null || System.Transactions.Transaction.Current != null)
            throw new InvalidOperationException("Source capture requires an explicit SQL Server transaction.");
        var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction.GetDbTransaction();
        command.CommandTimeout = CommandTimeoutSeconds;
        return command;
    }

    private static void AddParameter(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
