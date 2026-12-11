using Microsoft.EntityFrameworkCore;
using BonakMarket.Collections;
using BonakMarket.Core.Data;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Services;

/// <summary>Reads payload-free mapping history and closes interrupted lookup or creation records.</summary>
internal static class ErpCustomerMappingHistory
{
    internal static async Task<IPagedList<ErpSyncRun>> GetHistoryAsync(SmartDbContext db, int mappingId, string status, int page, CancellationToken ct)
    {
        if (mappingId <= 0 || page is < 1 or > 100000 ||
            (!string.IsNullOrEmpty(status) && status is not ("Running" or "Succeeded" or "Failed" or "Cancelled" or "Interrupted" or "RequiresReview")))
            throw new ErpIntegrationException("invalid_history_filter");
        if (!await db.Set<ErpCustomerMapping>().AnyAsync(x => x.Id == mappingId, ct))
            throw new ErpIntegrationException("mapping_not_found");
        var query = db.Set<ErpSyncRun>().AsNoTracking()
            .Where(x => x.CustomerMappingId == mappingId && (x.Operation == "CustomerLookup" || x.Operation == "CustomerCreate"));
        if (!string.IsNullOrEmpty(status)) query = query.Where(x => x.Status == status);
        return await query.OrderByDescending(x => x.StartedUtc).ThenByDescending(x => x.Id)
            .ToPagedList(page - 1, 25).LoadAsync(cancelToken: ct);
    }

    internal static Task<int> CloseInterruptedLookupsAsync(SmartDbContext db, int mappingId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return db.Set<ErpSyncRun>().Where(x => x.CustomerMappingId == mappingId &&
                x.Operation == "CustomerLookup" && x.Status == "Running")
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, "Interrupted")
                .SetProperty(x => x.ErrorCode, "previous_execution_interrupted")
                .SetProperty(x => x.FinishedUtc, (DateTime?)now), ct);
    }

    internal static Task<int> CloseInterruptedCreationAsync(SmartDbContext db, int mappingId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return db.Set<ErpSyncRun>().Where(x => x.CustomerMappingId == mappingId &&
                x.Operation == "CustomerCreate" && x.Status == "Running")
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, "RequiresReview")
                .SetProperty(x => x.ErrorCode, "customer_write_outcome_unknown")
                .SetProperty(x => x.FinishedUtc, (DateTime?)now), ct);
    }
}
