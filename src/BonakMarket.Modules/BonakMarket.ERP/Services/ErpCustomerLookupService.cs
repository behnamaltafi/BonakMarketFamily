using Microsoft.EntityFrameworkCore;
using BonakMarket.Collections;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;

namespace BonakMarket.ERP.Services;

/// <summary>Executes identity-checked customer lookups, profile previews and bounded read retries.</summary>
public sealed class ErpCustomerLookupService(SmartDbContext _db, ErpOperationRouter _router,
    ErpOperationLock _locks, ErpLocalCustomerReader _local, ErpCustomerMappingState _state)
{
    /// <summary>
    /// Build a transient preview for a currently linked customer after checking both identity keys.
    /// No customer data, relationship state or retry state is changed.
    /// </summary>
    internal async Task<ErpCustomerProfilePreview> GetProfilePreviewAsync(int customerId, string companyCode, CancellationToken ct,
        string expectedSource = null, Guid? expectedRevision = null)
    {
        if (customerId <= 0 || string.IsNullOrWhiteSpace(companyCode))
            throw new ErpIntegrationException("invalid_mapping_request");

        _state.RequireIndependentUnitOfWork();
        var initial = await _router.ResolveAsync(companyCode, "Customers", ct);
        await using var lease = await _locks.AcquireAsync(ErpOperationLock.ProductsKey(initial.Route.CompanyCode), ct);
        var c = await _state.CurrentAsync(initial, ct, expectedSource);
        var row = await _state.Query(c, customerId).AsNoTracking().SingleOrDefaultAsync(ct);
        if (row == null || row.Status != ErpCustomerSyncStatus.Linked || string.IsNullOrWhiteSpace(row.ErpCustomerId))
            throw new ErpIntegrationException("erp_profile_link_required");
        if (expectedRevision.HasValue && row.Revision != expectedRevision.Value)
            throw new ErpIntegrationException("mapping_changed_reload");

        var identity = await _local.ReadAsync(customerId, ct);
        var nationalCode = NationalCodeValidator.Normalize(identity.NationalCode);
        // A verified phone alone is insufficient to disclose an existing ERP profile.
        if (nationalCode == null || !NationalCodeValidator.IsValid(nationalCode))
            throw new ErpIntegrationException("erp_profile_national_code_required");

        var provider = _state.Provider(c);
        var (mobile, national) = await ErpCustomerMappingState.FindCandidatesAsync(provider, c, identity, ct);
        if (!ErpCustomerMappingState.MatchesLinked(row, mobile, national, identity))
            throw new ErpIntegrationException("erp_customer_identity_conflict");

        var matches = await provider.FindCustomerByIdAsync(c, row.ErpCustomerId, ct);
        if (matches.Count != 1 || matches[0].ExternalId != row.ErpCustomerId ||
            NationalCodeValidator.Normalize(matches[0].NationalCode) != nationalCode ||
            !string.Equals(matches[0].Mobile?.Trim(), mobile.Single(x => x.ExternalId == row.ErpCustomerId).Mobile?.Trim(), StringComparison.Ordinal))
            throw new ErpIntegrationException("erp_customer_identity_conflict");

        var preview = await ErpCustomerProfileProjector.ProjectAsync(_db, row, identity, matches[0], ct);
        await _state.RequireUnchangedIdentityAsync(identity, ct);
        return preview;
    }

    /// <summary>Lookup is read-only in ERP and cannot automatically claim an existing ERP account.</summary>
    internal async Task<ErpCustomerLookupResult> LookupCustomerAsync(int customerId, string companyCode, CancellationToken ct, string expectedSource = null)
    {
        _state.RequireIndependentUnitOfWork();
        var initial = await _router.ResolveAsync(companyCode, "Customers", ct);
        await using var lease = await _locks.AcquireAsync(ErpOperationLock.ProductsKey(initial.Route.CompanyCode), ct);
        var c = await _state.CurrentAsync(initial, ct, expectedSource);
        var identity = await _local.ReadAsync(customerId, ct);
        var row = await _state.GetOrCreateAsync(c, customerId, ct);
        return await ExecuteLookupAsync(c, row, identity, false, ct);
    }

    /// <summary>Retry a due lookup only; stale revisions and obsolete ERP sources cannot be replayed.</summary>
    internal async Task RetryLookupAsync(int mappingId, Guid revision, CancellationToken ct)
    {
        _state.RequireIndependentUnitOfWork();
        var existing = await _db.Set<ErpCustomerMapping>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == mappingId, ct);
        if (existing == null) return;
        await using var lease = await _locks.AcquireAsync(ErpOperationLock.ProductsKey(existing.CompanyCode), ct);
        var row = await _db.Set<ErpCustomerMapping>().SingleOrDefaultAsync(x => x.Id == mappingId, ct);
        if (row == null || row.Revision != revision || row.NextLookupRetryUtc == null || row.NextLookupRetryUtc > DateTime.UtcNow)
            return;

        if (row.Status is ErpCustomerSyncStatus.RequiresReview or ErpCustomerSyncStatus.PendingCreation)
        {
            row.NextLookupRetryUtc = null;
            await _state.SaveAsync(row, ct);
            return;
        }

        await _state.CloseInterruptedLookupsAsync(row.Id, ct);
        if (row.LookupAttemptCount >= ErpCustomerRetryPolicy.MaxAttempts)
        {
            ErpCustomerMappingState.SetState(row, ErpCustomerSyncStatus.Failed, "lookup_retry_exhausted");
            await _state.SaveAsync(row, ct);
            return;
        }

        ErpConnection c;
        ErpLocalCustomerIdentity identity;
        try
        {
            var current = await _router.ResolveAsync(row.CompanyCode, "Customers", ct);
            c = current.Connection;
            if (!string.Equals(c.SourceCode, row.SourceCode, StringComparison.OrdinalIgnoreCase))
                throw new ErpIntegrationException("operation_connection_mismatch");
            identity = await _local.ReadAsync(row.CustomerId, ct);
        }
        catch (ErpIntegrationException ex)
        {
            // Configuration or local identity no longer permits a lookup. Do not retry a different source.
            ErpCustomerMappingState.SetState(row, ErpCustomerSyncStatus.Failed, ErpCustomerRetryPolicy.SafeCode(ex));
            await _state.SaveAsync(row, ct);
            return;
        }

        await ExecuteLookupAsync(c, row, identity, true, ct);
    }

    /// <summary>Cancel a queued read retry without clearing a review or uncertain write state.</summary>
    internal async Task CancelLookupRetryAsync(int mappingId, Guid revision, CancellationToken ct)
    {
        _state.RequireIndependentUnitOfWork();
        var existing = await _state.ReadRowAsync(mappingId, ct);
        await using var lease = await _locks.AcquireAsync(ErpOperationLock.ProductsKey(existing.CompanyCode), ct);
        var row = await _state.CheckedRowAsync(mappingId, revision, ct);
        if (!row.NextLookupRetryUtc.HasValue) return;
        var interrupted = await _state.CloseInterruptedLookupsAsync(row.Id, ct);
        if (interrupted > 0 && row.Status is not (ErpCustomerSyncStatus.RequiresReview or ErpCustomerSyncStatus.PendingCreation))
            ErpCustomerMappingState.SetState(row, ErpCustomerSyncStatus.Failed, "lookup_retry_cancelled");
        row.NextLookupRetryUtc = null;
        await _state.SaveAsync(row, ct);
    }

    private async Task<ErpCustomerLookupResult> ExecuteLookupAsync(ErpConnection c, ErpCustomerMapping row,
        ErpLocalCustomerIdentity identity, bool retry, CancellationToken ct)
    {
        await _state.CloseInterruptedLookupsAsync(row.Id, ct);
        if (row.Status == ErpCustomerSyncStatus.PendingCreation)
            await _state.CloseInterruptedCreationAsync(row.Id, ct);
        var canRetry = row.Status is not (ErpCustomerSyncStatus.RequiresReview or ErpCustomerSyncStatus.PendingCreation);
        row.LookupAttemptCount = retry ? row.LookupAttemptCount + 1 : 1;
        // Durable recovery deadline for an interrupted read. The company lock prevents concurrent execution.
        row.NextLookupRetryUtc = canRetry ? DateTime.UtcNow.AddMinutes(15) : null;
        var run = new ErpSyncRun
        {
            ConnectionId = c.Id, Operation = "CustomerLookup", Status = "Running",
            StartedUtc = DateTime.UtcNow, CorrelationId = Guid.NewGuid(),
            CustomerMappingId = row.Id, AttemptNumber = row.LookupAttemptCount
        };
        _db.Set<ErpSyncRun>().Add(run);
        await _state.SaveAsync(row, ct, run);

        try
        {
            var provider = _state.Provider(c);
            var (mobile, national) = await ErpCustomerMappingState.FindCandidatesAsync(provider, c, identity, ct);
            var candidates = mobile.Concat(national).DistinctBy(x => x.ExternalId).ToArray();
            row.LastLookupUtc = DateTime.UtcNow;
            await _state.RequireUnchangedIdentityAsync(identity, ct);

            if (row.Status == ErpCustomerSyncStatus.PendingCreation)
                ErpCustomerMappingState.SetState(row, ErpCustomerSyncStatus.RequiresReview, "customer_write_outcome_unknown");
            else if (row.Status == ErpCustomerSyncStatus.RequiresReview)
                ErpCustomerMappingState.SetState(row, row.Status, row.LastErrorCode);
            else if (row.ErpCustomerId != null)
            {
                if (ErpCustomerMappingState.MatchesLinked(row, mobile, national, identity))
                {
                    row.LastSyncedUtc = DateTime.UtcNow;
                    ErpCustomerMappingState.SetState(row, ErpCustomerSyncStatus.Linked, null);
                }
                else
                    ErpCustomerMappingState.SetState(row, ErpCustomerSyncStatus.RequiresReview, "erp_customer_identity_conflict");
            }
            else if (candidates.Length == 0)
                ErpCustomerMappingState.SetState(row, ErpCustomerSyncStatus.NotFound, null);
            else
                ErpCustomerMappingState.SetState(row, ErpCustomerSyncStatus.RequiresReview, candidates.Length > 1 || mobile.Count > 1 || national.Count > 1
                    ? "erp_customer_ambiguous" : "erp_customer_review_required");

            run.Status = "Succeeded";
            run.Rows = candidates.Length;
            run.FinishedUtc = DateTime.UtcNow;
            await _state.SaveAsync(row, ct, run);
            return new ErpCustomerLookupResult(row, candidates);
        }
        catch (Exception ex) when (ex is not ErpIntegrationException { Code: "mapping_changed_reload" or "mapping_persistence_failed" or "erp_independent_unit_of_work_required" })
        {
            var code = ErpCustomerRetryPolicy.SafeCode(ex);
            var review = row.Status is ErpCustomerSyncStatus.RequiresReview or ErpCustomerSyncStatus.PendingCreation;
            ErpCustomerMappingState.SetState(row, review ? ErpCustomerSyncStatus.RequiresReview : ErpCustomerSyncStatus.Failed,
                review ? row.LastErrorCode ?? "customer_write_outcome_unknown" : code);
            if (canRetry && !review)
                row.NextLookupRetryUtc = ErpCustomerRetryPolicy.NextAttemptUtc(row.LookupAttemptCount, code, DateTime.UtcNow);
            run.Status = ex is OperationCanceledException ? "Cancelled" : "Failed";
            run.ErrorCode = code;
            run.FinishedUtc = DateTime.UtcNow;
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            // A failed persistence attempt detaches both records. Keep durable recovery state rather than attempting a detached save.
            if (_db.Entry(row).State == EntityState.Detached || _db.Entry(run).State == EntityState.Detached)
                throw;
            try { await _state.SaveAsync(row, cleanup.Token, run); }
            catch { /* The durable running record and recovery deadline survive a failed cleanup. */ }
            throw;
        }
    }
}
