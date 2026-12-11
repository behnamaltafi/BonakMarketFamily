using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using BonakMarket.Core.Data;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Services;

/// <summary>Runs a small batch of explicitly queued orders using independent scopes.</summary>
public sealed class ErpNativeOrderQueueRunner(SmartDbContext db, IServiceScopeFactory scopes)
{
    public ILogger Logger { get; set; } = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

    /// <summary>Dispatch queued orders; Pending, ReviewRequired and completed rows are never selected.</summary>
    public async Task RunDueAsync(CancellationToken ct)
    {
        var ids = await db.Set<ErpSyncRun>().AsNoTracking().Where(x => x.Operation == "CreateOrder" && x.Status == "Queued")
            .OrderBy(x => x.Id).Select(x => x.Id).Take(5).ToArrayAsync(ct);
        await RunBatchAsync(ids, false, ct);
        var receipts = await db.Set<ErpSyncRun>().AsNoTracking()
            .Where(x => x.Operation == "CreateReceipt" && (x.Status == "AwaitingInvoice" || x.Status == "ReceiptReported"))
            .OrderBy(x => x.AttemptNumber ?? 0).ThenBy(x => x.Id).Select(x => x.Id).Take(5).ToArrayAsync(ct);
        await RunBatchAsync(receipts, true, ct);
    }

    private async Task RunBatchAsync(int[] ids, bool receipt, CancellationToken ct)
    {
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            await using var scope = scopes.CreateAsyncScope();
            try
            {
                if (receipt)
                    await scope.ServiceProvider.GetRequiredService<ErpReceiptAutomation>().ProcessAsync(id, ct);
                else
                    await scope.ServiceProvider.GetRequiredService<ErpNativeOrderQueue>().DispatchAsync(id, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (ErpIntegrationException ex) when (ex.Code == "operation_already_running")
            {
                // A concurrent operator or worker owns the company lock.
            }
            catch (Exception ex)
            {
                Logger.LogWarning("ERP queued sales operation {RunId} failed: {Code}", id,
                    ex is ErpIntegrationException erp ? erp.Code : "queued_order_failed");
            }
        }
    }
}
