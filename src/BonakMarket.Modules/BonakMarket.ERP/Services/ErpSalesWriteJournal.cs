using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Services;

/// <summary>Records durable intent before a single external submission. Does not authorize automatic replay.</summary>
public sealed class ErpSalesWriteJournal(SmartDbContext db)
{
    internal void EnsureIndependentScope()
    {
        if (db.Database.CurrentTransaction != null || System.Transactions.Transaction.Current != null || db.ChangeTracker.HasChanges())
            throw new ErpIntegrationException("sales_write_requires_independent_scope");
    }

    // Caller holds the company application lock shared with route/configuration edits.
    internal async Task<ErpSalesWriteResult> ExecuteAsync(ErpConnection connection, string operation, Guid correlationId,
        Func<CancellationToken, Task<ErpSalesWriteResult>> submit, CancellationToken ct)
    {
        EnsureIndependentScope();
        if (correlationId == Guid.Empty)
            throw new ErpIntegrationException("invalid_sales_correlation");
        var company = connection.CompanyCode;
        if (await db.Set<ErpSyncRun>().AsNoTracking().AnyAsync(x => x.Operation == operation &&
            x.CorrelationId == correlationId && db.Set<ErpConnection>().Any(c => c.Id == x.ConnectionId && c.CompanyCode == company), ct))
            throw new ErpIntegrationException("sales_write_already_attempted");

        var run = new ErpSyncRun
        {
            ConnectionId = connection.Id,
            Operation = operation,
            CorrelationId = correlationId,
            Status = "Pending",
            StartedUtc = DateTime.UtcNow
        };
        db.Set<ErpSyncRun>().Add(run);
        await db.SaveChangesAsync(ct);

        try
        {
            var result = await submit(ct);
            using var finish = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            run.Status = result.ReportedSuccess ? "ReportedSuccess" : "ReviewRequired";
            run.ErrorCode = result.ErrorCode;
            run.Rows = result.Documents.Count;
            run.FinishedUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(finish.Token);
            return result;
        }
        catch
        {
            // The request may have been accepted even when the response or local save failed.
            // A Pending row also blocks a replay if the database cannot be reached.
            db.Entry(run).State = EntityState.Detached;
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                await db.Set<ErpSyncRun>().Where(x => x.Id == run.Id)
                    .ExecuteUpdateAsync(x => x.SetProperty(r => r.Status, "ReviewRequired")
                        .SetProperty(r => r.ErrorCode, "erp_write_outcome_unknown")
                        .SetProperty(r => r.FinishedUtc, (DateTime?)DateTime.UtcNow), cleanup.Token);
            }
            catch
            {
                // Preserve the durable Pending marker when cleanup cannot be persisted.
            }
            throw new ErpIntegrationException("erp_write_outcome_unknown");
        }
    }

    /// <summary>Return metadata for a known company and operation. No external response or PII is stored.</summary>
    public async Task<ErpSalesWriteStatus> GetStatusAsync(string companyCode, string operation, Guid correlationId, CancellationToken ct)
        => await db.Set<ErpSyncRun>().AsNoTracking()
            .Where(x => x.Operation == operation && x.CorrelationId == correlationId &&
                db.Set<ErpConnection>().Any(c => c.Id == x.ConnectionId && c.CompanyCode == companyCode))
            .Select(x => new ErpSalesWriteStatus(correlationId, x.Operation, x.Status, x.ErrorCode, x.StartedUtc, x.FinishedUtc))
            .SingleOrDefaultAsync(ct);
}
