using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Services;

/// <summary>Records the start of a bounded catalog page under the caller's existing company lock.</summary>
internal static class ErpCatalogRunJournal
{
    internal static async Task<ErpSyncRun> StartAsync(SmartDbContext db, ErpConnection connection,
        string operation, int offset, DateTime started, CancellationToken ct)
    {
        await db.Set<ErpSyncRun>().Where(x => x.ConnectionId == connection.Id && x.Operation == operation && x.Status == "Running")
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Interrupted")
                .SetProperty(x => x.ErrorCode, "previous_execution_interrupted")
                .SetProperty(x => x.FinishedUtc, (DateTime?)started), ct);
        var run = new ErpSyncRun
        {
            ConnectionId = connection.Id, Operation = operation, Status = "Running", StartedUtc = started,
            Offset = offset, CorrelationId = Guid.NewGuid()
        };
        db.Set<ErpSyncRun>().Add(run);
        await db.SaveChangesAsync(ct);
        return run;
    }
}
