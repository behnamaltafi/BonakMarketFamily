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
    internal const int WindowLimit = 500;
    private const int CommandTimeoutSeconds = 10;

    internal async Task<CaptureSourceSnapshot> ProbeAsync(CancellationToken ct)
    {
        var tables = CaptureSourceModel.GetTables(db);
        await using var command = CreateCommand();
        string values = string.Join(", ", tables.Select((table, i) =>
        {
            AddParameter(command, "@name" + i, table.QualifiedName);
            AddParameter(command, "@ef" + i, table.EfName);
            return $"({i}, @name{i}, @ef{i})";
        }));
        command.CommandText = $"""
            SELECT s.Kind, o.object_id, t.begin_version,
                   CHANGE_TRACKING_MIN_VALID_VERSION(o.object_id),
                   CHANGE_TRACKING_CURRENT_VERSION(),
                   d.snapshot_isolation_state,
                   HAS_PERMS_BY_NAME(s.QualifiedName, 'OBJECT', 'VIEW CHANGE TRACKING'),
                   HAS_PERMS_BY_NAME(s.QualifiedName, 'OBJECT', 'SELECT')
            FROM (VALUES {values}) s(Kind, QualifiedName, EfName)
            LEFT JOIN sys.objects o ON o.object_id = OBJECT_ID(s.QualifiedName, 'U')
                AND o.object_id = OBJECT_ID(s.EfName, 'U')
            LEFT JOIN sys.change_tracking_tables t ON t.object_id = o.object_id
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
                Enumerable.Range(1, 7).Any(reader.IsDBNull) ||
                reader.GetByte(5) != 1 || reader.GetInt32(6) != 1 || reader.GetInt32(7) != 1)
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
            index++;
        }

        if (index != tables.Length || !current.HasValue)
            return null;
        return new(current.Value, minimum,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(signature.ToString()))));
    }

    internal async Task<CaptureSourceChange[]> ReadChangesAsync(CaptureSourceTable table,
        long afterVersion, long throughVersion, int limit, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(afterVersion);
        ArgumentOutOfRangeException.ThrowIfLessThan(throughVersion, afterVersion);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, WindowLimit + 1);
        await using var command = CreateCommand();
        AddParameter(command, "@after", afterVersion);
        AddParameter(command, "@limit", limit);
        // Do not filter out a later version: any row outside the snapshot is a fault.
        command.CommandText = $"""
            SELECT TOP (@limit) c.{table.KeyColumn}, c.SYS_CHANGE_VERSION, c.SYS_CHANGE_OPERATION
            FROM CHANGETABLE(CHANGES {table.QualifiedName}, @after) AS c
            ORDER BY c.SYS_CHANGE_VERSION, c.{table.KeyColumn}
            """;
        var rows = new List<CaptureSourceChange>(limit);
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            int id = reader.GetInt32(0);
            long version = reader.GetInt64(1);
            string operation = reader.GetString(2);
            if (id <= 0 || version <= afterVersion || version > throughVersion ||
                operation is not ("I" or "U" or "D"))
                throw new InvalidOperationException("The change tracking window is invalid.");
            rows.Add(new(id, version, operation));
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
