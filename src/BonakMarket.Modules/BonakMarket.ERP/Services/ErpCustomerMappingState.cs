using Microsoft.EntityFrameworkCore;
using BonakMarket.Collections;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;

namespace BonakMarket.ERP.Services;

/// <summary>Shared relationship invariants and persistence for customer mapping workflows in the existing scoped context.</summary>
public sealed class ErpCustomerMappingState(SmartDbContext _db, ErpOperationRouter _router,
    ErpProviderResolver _providers, ErpLocalCustomerReader _local)
{
    internal Task<int> CloseInterruptedLookupsAsync(int mappingId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return _db.Set<ErpSyncRun>().Where(x => x.CustomerMappingId == mappingId &&
                x.Operation == "CustomerLookup" && x.Status == "Running")
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, "Interrupted")
                .SetProperty(x => x.ErrorCode, "previous_execution_interrupted")
                .SetProperty(x => x.FinishedUtc, (DateTime?)now), ct);
    }

    internal Task<int> CloseInterruptedCreationAsync(int mappingId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return _db.Set<ErpSyncRun>().Where(x => x.CustomerMappingId == mappingId &&
                x.Operation == "CustomerCreate" && x.Status == "Running")
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, "RequiresReview")
                .SetProperty(x => x.ErrorCode, "customer_write_outcome_unknown")
                .SetProperty(x => x.FinishedUtc, (DateTime?)now), ct);
    }

    internal IQueryable<ErpCustomerMapping> Query(ErpConnection c, int customerId)
        => _db.Set<ErpCustomerMapping>().Where(x => x.CustomerId == customerId && x.CompanyCode == c.CompanyCode && x.SourceCode == c.SourceCode);

    internal IErpCustomerProvider Provider(ErpConnection c) => _providers.Resolve<IErpCustomerProvider>(c.Provider);

    internal async Task<ErpConnection> CurrentAsync((ErpOperationConfiguration Route, ErpConnection Connection) initial,
        CancellationToken ct, string expectedSource = null)
    {
        var current = await _router.ResolveAsync(initial.Route.CompanyCode, "Customers", ct);
        if (current.Route.Revision != initial.Route.Revision || current.Connection.Id != initial.Connection.Id ||
            current.Connection.ConfigurationVersion != initial.Connection.ConfigurationVersion ||
            (expectedSource != null && !string.Equals(expectedSource, current.Connection.SourceCode, StringComparison.OrdinalIgnoreCase)))
            throw new ErpIntegrationException("operation_connection_mismatch");
        return current.Connection;
    }

    internal async Task<ErpCustomerMapping> GetOrCreateAsync(ErpConnection c, int customerId, CancellationToken ct)
    {
        var row = await Query(c, customerId).SingleOrDefaultAsync(ct);
        if (row != null) return row;

        row = new ErpCustomerMapping
        {
            CustomerId = customerId,
            CompanyCode = c.CompanyCode,
            SourceCode = c.SourceCode,
            ReferenceCode = "BONAK-CUSTOMER-" + Guid.NewGuid().ToString("N"),
            Status = ErpCustomerSyncStatus.PendingLookup,
            CreatedOnUtc = DateTime.UtcNow
        };
        _db.Set<ErpCustomerMapping>().Add(row);
        await SaveAsync(row, ct);
        return row;
    }

    internal async Task<ErpCustomerMapping> ReadRowAsync(int id, CancellationToken ct)
        => await _db.Set<ErpCustomerMapping>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new ErpIntegrationException("mapping_not_found");

    internal async Task<ErpCustomerMapping> CheckedRowAsync(int id, Guid revision, CancellationToken ct)
    {
        var row = await _db.Set<ErpCustomerMapping>().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new ErpIntegrationException("mapping_not_found");
        if (row.Revision != revision) throw new ErpIntegrationException("mapping_changed_reload");
        return row;
    }

    internal static async Task<(IReadOnlyList<ErpCustomer> Mobile, IReadOnlyList<ErpCustomer> National)> FindCandidatesAsync(
        IErpCustomerProvider provider, ErpConnection c, ErpLocalCustomerIdentity identity, CancellationToken ct)
    {
        var mobile = await provider.FindCustomerByMobileAsync(c, identity.Mobile, ct);
        var national = string.IsNullOrWhiteSpace(identity.NationalCode)
            ? Array.Empty<ErpCustomer>()
            : await provider.FindCustomerByNationalCodeAsync(c, identity.NationalCode, ct);
        return (mobile, national);
    }

    internal static bool MatchesLinked(ErpCustomerMapping row, IReadOnlyList<ErpCustomer> mobile,
        IReadOnlyList<ErpCustomer> national, ErpLocalCustomerIdentity identity)
    {
        if (row.ApprovedAmbiguity)
            return !string.IsNullOrWhiteSpace(identity.NationalCode) &&
                mobile.Count(x => x.ExternalId == row.ErpCustomerId) == 1 && national.Count(x => x.ExternalId == row.ErpCustomerId) == 1;

        return mobile.Count == 1 && mobile[0].ExternalId == row.ErpCustomerId &&
            (string.IsNullOrWhiteSpace(identity.NationalCode) || (national.Count == 1 && national[0].ExternalId == row.ErpCustomerId));
    }

    internal async Task RequireUnchangedIdentityAsync(ErpLocalCustomerIdentity identity, CancellationToken ct)
    {
        if (await _local.ReadAsync(identity.Id, ct) != identity)
            throw new ErpIntegrationException("local_customer_changed");
    }

    internal async Task BindAsync(ErpCustomerMapping row, string externalId, string code, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(externalId) || externalId.Length > 150 || string.IsNullOrWhiteSpace(code) || code.Length > 150)
            throw new ErpIntegrationException("invalid_customer_row");
        if (await _db.Set<ErpCustomerMapping>().AnyAsync(x => x.Id != row.Id && x.CompanyCode == row.CompanyCode &&
            x.SourceCode == row.SourceCode && x.ErpCustomerId == externalId, ct))
            throw new ErpIntegrationException("erp_customer_already_linked");
        row.ErpCustomerId = externalId;
        row.ErpCustomerCode = code;
        row.LastSyncedUtc = DateTime.UtcNow;
        SetState(row, ErpCustomerSyncStatus.Linked, null);
    }

    internal static void SetState(ErpCustomerMapping row, ErpCustomerSyncStatus status, string error)
    {
        row.Status = status;
        row.LastErrorCode = error;
        row.NextLookupRetryUtc = null;
    }

    internal async Task SaveAsync(ErpCustomerMapping row, CancellationToken ct, ErpSyncRun run = null)
    {
        if (_db.ChangeTracker.Entries().Any(x => !ReferenceEquals(x.Entity, row) && !ReferenceEquals(x.Entity, run) &&
            (x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)))
        {
            _db.Entry(row).State = EntityState.Detached;
            if (run != null) _db.Entry(run).State = EntityState.Detached;
            throw new ErpIntegrationException("erp_independent_unit_of_work_required");
        }
        row.UpdatedOnUtc = DateTime.UtcNow;
        row.Revision = Guid.NewGuid();
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            _db.Entry(row).State = EntityState.Detached;
            if (run != null) _db.Entry(run).State = EntityState.Detached;
            throw new ErpIntegrationException("mapping_changed_reload");
        }
        catch (DbUpdateException)
        {
            _db.Entry(row).State = EntityState.Detached;
            if (run != null) _db.Entry(run).State = EntityState.Detached;
            throw new ErpIntegrationException("mapping_persistence_failed");
        }
        catch
        {
            _db.Entry(row).State = EntityState.Detached;
            if (run != null) _db.Entry(run).State = EntityState.Detached;
            throw;
        }
    }

    internal void RequireIndependentUnitOfWork()
    {
        if (_db.Database.CurrentTransaction != null || System.Transactions.Transaction.Current != null || _db.ChangeTracker.HasChanges())
            throw new ErpIntegrationException("erp_independent_unit_of_work_required");

        // A caller may use the same scope again. Read the mapping afresh under the company lock.
        foreach (var entry in _db.ChangeTracker.Entries().Where(x => x.Entity is ErpCustomerMapping || x.Entity is ErpSyncRun).ToArray())
            entry.State = EntityState.Detached;
    }
}
