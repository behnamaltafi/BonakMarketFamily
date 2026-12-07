using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BonakMarket.Core.Data;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Services;

/// <summary>Processes only due read retries recorded by an explicit customer lookup.</summary>
public sealed class ErpCustomerRetryRunner(SmartDbContext db, IServiceScopeFactory scopes)
{
    /// <summary>Gets or sets the native contextual logger.</summary>
    public ILogger Logger { get; set; } = NullLogger.Instance;

    public async Task RunDueAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var due = await db.Set<ErpCustomerMapping>().AsNoTracking()
            .Where(x => x.NextLookupRetryUtc != null && x.NextLookupRetryUtc <= now)
            .OrderBy(x => x.NextLookupRetryUtc).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.Revision }).Take(10).ToArrayAsync(ct);

        foreach (var row in due)
        {
            ct.ThrowIfCancellationRequested();
            await using var scope = scopes.CreateAsyncScope();
            try
            {
                await scope.ServiceProvider.GetRequiredService<ErpCustomerMappingService>()
                    .RetryLookupAsync(row.Id, row.Revision, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (ErpIntegrationException ex) when (ex.Code is "operation_already_running" or "mapping_changed_reload") { }
            catch (Exception ex)
            {
                Logger.LogWarning("ERP customer lookup retry {MappingId}: {Code}", row.Id, ErpCustomerRetryPolicy.SafeCode(ex));
            }
        }
    }
}
