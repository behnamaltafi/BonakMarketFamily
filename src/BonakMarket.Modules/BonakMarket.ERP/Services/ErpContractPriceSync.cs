using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Common;
using BonakMarket.Core.Data;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Services;

/// <summary>Stages bounded complete product rate snapshots in the existing ERP operation scheduler.</summary>
public sealed class ErpContractPriceSync(SmartDbContext db, ErpProviderResolver providers, ErpProtectedMetadata metadata)
{
    internal const string Operation = "ContractPriceSync";
    internal const string KeyGroup = "ErpContractPrice";
    internal const string Key = "BonakMarket.ERP.ContractPrice.v1";

    internal async Task<int> RunPageAsync(ErpConnection connection, ErpOperationConfiguration route, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction != null || db.ChangeTracker.HasChanges() ||
            route.BatchSize is < 1 or > 10 || route.NextOffset < 0 ||
            !route.Enabled || !route.ScheduleEnabled || route.Operation != Operation || route.ConnectionId != connection.Id ||
            route.CompanyCode != connection.CompanyCode)
            throw new ErpIntegrationException("erp_contract_price_sync_scope_invalid");
        var provider = providers.Resolve<IErpContractPriceProvider>(connection.Provider);
        var policy = provider.GetContractPricingSettings(connection);
        if (!policy.Enabled)
            throw new ErpIntegrationException("erp_contract_price_policy_unverified");

        if (!await db.Set<ErpOperationConfiguration>().AsNoTracking().AnyAsync(x => x.Id == route.Id &&
                x.Revision == route.Revision && x.Enabled && x.ScheduleEnabled && x.ConnectionId == connection.Id, ct) ||
            !await db.Set<ErpConnection>().AsNoTracking().AnyAsync(x => x.Id == connection.Id &&
                x.ConfigurationVersion == connection.ConfigurationVersion && x.Enabled, ct))
            throw new ErpIntegrationException("erp_contract_price_configuration_changed");

        var started = DateTime.UtcNow;
        await db.Set<ErpSyncRun>().Where(x => x.ConnectionId == connection.Id && x.Operation == Operation && x.Status == "Running")
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Interrupted")
                .SetProperty(x => x.ErrorCode, "previous_execution_interrupted")
                .SetProperty(x => x.FinishedUtc, (DateTime?)started), ct);
        var run = new ErpSyncRun
        {
            ConnectionId = connection.Id, Operation = Operation, Status = "Running", StartedUtc = started,
            Offset = route.NextOffset, CorrelationId = Guid.NewGuid()
        };
        db.Set<ErpSyncRun>().Add(run);
        await db.SaveChangesAsync(ct);
        try
        {
            var mappings = await db.Set<ErpCatalogProduct>().AsNoTracking()
                .Where(x => x.CompanyCode == connection.CompanyCode && x.SourceCode == connection.SourceCode && x.ProductId.HasValue)
                .OrderBy(x => x.Id).Skip(route.NextOffset).Take(route.BatchSize).ToListAsync(ct);
            var snapshots = new List<ErpContractPriceSnapshot>();
            var oversized = 0;
            foreach (var mapping in mappings)
            {
                var fetched = DateTime.UtcNow;
                IReadOnlyList<ErpContractRate> rates;
                try
                {
                    var rows = await provider.GetProductPricesAsync(connection, mapping.ExternalId, ct);
                    if (rows.Count > 1000 || rows.Any(x => x.ProductExternalId != mapping.ExternalId) ||
                        rows.Select(x => x.ExternalId).Distinct(StringComparer.Ordinal).Count() != rows.Count)
                        throw new ErpIntegrationException("erp_contract_price_feed_invalid");
                    rates = rows.Select(x => ErpContractPricePolicy.Project(x, policy)).ToArray();
                }
                catch (ErpIntegrationException ex) when (ex.Code == "erp_contract_price_limit")
                {
                    // Incomplete product snapshots must never publish a partial set of rates.
                    // Publish an empty snapshot (native fallback) so a large product cannot starve the whole schedule.
                    oversized++;
                    rates = Array.Empty<ErpContractRate>();
                }
                snapshots.Add(new(mapping.Id, mapping.ProductId.Value, mapping.ExternalId,
                    connection.ConfigurationVersion, route.Revision, fetched, rates));
            }
    
            using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            if (!await db.Set<ErpOperationConfiguration>().AsNoTracking().AnyAsync(x => x.Id == route.Id &&
                x.Revision == route.Revision && x.Enabled && x.ScheduleEnabled && x.ConnectionId == connection.Id, ct) ||
                !await db.Set<ErpConnection>().AsNoTracking().AnyAsync(x => x.Id == connection.Id &&
                    x.ConfigurationVersion == connection.ConfigurationVersion && x.Enabled, ct))
                throw new ErpIntegrationException("erp_contract_price_configuration_changed");
            var ids = mappings.Select(x => x.Id).ToArray();
            var current = await db.Set<ErpCatalogProduct>().AsNoTracking().Where(x => ids.Contains(x.Id))
                .Select(x => new { x.Id, x.ProductId, x.ExternalId }).ToListAsync(ct);
            var attributes = await db.GenericAttributes.Where(x => ids.Contains(x.EntityId) &&
                x.KeyGroup == KeyGroup && x.Key == Key && x.StoreId == 0).ToListAsync(ct);
            int applied = 0;
            foreach (var snapshot in snapshots)
            {
                if (!current.Any(x => x.Id == snapshot.MappingId && x.ProductId == snapshot.ProductId && x.ExternalId == snapshot.ExternalId))
                    continue;
                var existing = attributes.Where(x => x.EntityId == snapshot.MappingId).ToArray();
                if (existing.Length > 1)
                    throw new ErpIntegrationException("erp_contract_price_snapshot_ambiguous");
                if (existing.Length == 0)
                    db.GenericAttributes.Add(new GenericAttribute
                    {
                        EntityId = snapshot.MappingId, KeyGroup = KeyGroup, Key = Key, StoreId = 0,
                        Value = metadata.Protect(ErpProtectedMetadata.PricesPurpose, snapshot.MappingId, snapshot)
                    });
                else
                    existing[0].Value = metadata.Protect(ErpProtectedMetadata.PricesPurpose, snapshot.MappingId, snapshot);
                applied++;
            }
            run.Status = "Succeeded";
            run.Rows = applied;
            run.ErrorCode = oversized > 0 ? "erp_contract_price_limit" : null;
            run.FinishedUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return mappings.Count;
        }
        catch (Exception ex)
        {
            // The caller provided a clean independent context. Discard rolled-back staged values
            // so another route cannot accidentally persist them on the next SaveChanges.
            db.ChangeTracker.Clear();
            var cancelled = ex is OperationCanceledException && ct.IsCancellationRequested;
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                await db.Set<ErpSyncRun>().Where(x => x.Id == run.Id && x.Status == "Running")
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, cancelled ? "Cancelled" : "Failed")
                        .SetProperty(x => x.ErrorCode, cancelled ? "cancelled" : ex is ErpIntegrationException erp ? erp.Code : "erp_contract_price_sync_failed")
                        .SetProperty(x => x.FinishedUtc, (DateTime?)DateTime.UtcNow), cleanup.Token);
            }
            catch { /* The next job marks an abandoned Running record interrupted. */ }
            throw;
        }
    }
}
