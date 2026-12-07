using Microsoft.EntityFrameworkCore;
using BonakMarket.Collections;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;

namespace BonakMarket.ERP.Services;

/// <summary>Manages local-to-ERP relationships. Only trusted application code may call this service.</summary>
public sealed class ErpCustomerMappingService(SmartDbContext _db, ErpOperationRouter _router,
    ErpOperationLock _locks, ErpLocalCustomerReader _local, ErpCustomerMappingState _state,
    ErpCustomerLookupService _lookup, ErpCustomerRegistrationService _registration)
{
    /// <summary>Returns the relationship in the current configured source, never in another source.</summary>
    public async Task<ErpCustomerMapping> FindMappingAsync(int customerId, string companyCode, CancellationToken ct)
    {
        await _local.ReadAsync(customerId, ct);
        var (_, c) = await _router.ResolveAsync(companyCode, "Customers", ct);
        return await _state.Query(c, customerId).AsNoTracking().SingleOrDefaultAsync(ct);
    }

    /// <summary>Returns the current relationship state without creating or changing any record.</summary>
    public async Task<ErpCustomerSyncStatus?> GetSyncStatusAsync(int customerId, string companyCode, CancellationToken ct)
        => (await FindMappingAsync(customerId, companyCode, ct))?.Status;

    /// <summary>Search existing relationships without retrieving ERP customer profiles.</summary>
    public async Task<IPagedList<ErpCustomerMapping>> GetPageAsync(string companyCode, int? customerId,
        ErpCustomerSyncStatus? status, string externalId, int page, int pageSize, CancellationToken ct)
    {
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100 ||
            companyCode?.Length > 80 || externalId?.Length > 150 || (status.HasValue && !Enum.IsDefined(status.Value)))
            throw new ErpIntegrationException("invalid_mapping_filter");

        var query = _db.Set<ErpCustomerMapping>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(companyCode))
            query = query.Where(x => x.CompanyCode == companyCode.Trim());
        if (customerId.HasValue)
            query = query.Where(x => x.CustomerId == customerId.Value);
        if (status.HasValue)
            query = query.Where(x => x.Status == status.Value);
        if (!string.IsNullOrWhiteSpace(externalId))
            query = query.Where(x => x.ErpCustomerId == externalId.Trim() || x.ErpCustomerCode == externalId.Trim());
        return await query.OrderByDescending(x => x.UpdatedOnUtc).ThenByDescending(x => x.Id)
            .ToPagedList(page - 1, pageSize).LoadAsync(cancelToken: ct);
    }

    /// <summary>
    /// Build a transient preview for a currently linked customer after checking both identity keys.
    /// No customer data, relationship state or retry state is changed.
    /// </summary>
    public Task<ErpCustomerProfilePreview> GetProfilePreviewAsync(int customerId, string companyCode, CancellationToken ct,
        string expectedSource = null, Guid? expectedRevision = null)
        => _lookup.GetProfilePreviewAsync(customerId, companyCode, ct, expectedSource, expectedRevision);

    /// <summary>Read bounded, payload-free execution history for one customer relationship.</summary>
    public async Task<IPagedList<ErpSyncRun>> GetHistoryAsync(int mappingId, string status, int page, CancellationToken ct)
    {
        if (mappingId <= 0 || page is < 1 or > 100000 ||
            (!string.IsNullOrEmpty(status) && status is not ("Running" or "Succeeded" or "Failed" or "Cancelled" or "Interrupted" or "RequiresReview")))
            throw new ErpIntegrationException("invalid_history_filter");
        if (!await _db.Set<ErpCustomerMapping>().AnyAsync(x => x.Id == mappingId, ct))
            throw new ErpIntegrationException("mapping_not_found");
        var query = _db.Set<ErpSyncRun>().AsNoTracking()
            .Where(x => x.CustomerMappingId == mappingId && (x.Operation == "CustomerLookup" || x.Operation == "CustomerCreate"));
        if (!string.IsNullOrEmpty(status)) query = query.Where(x => x.Status == status);
        return await query.OrderByDescending(x => x.StartedUtc).ThenByDescending(x => x.Id)
            .ToPagedList(page - 1, 25).LoadAsync(cancelToken: ct);
    }

    /// <summary>Lookup is read-only in ERP and cannot automatically claim an existing ERP account.</summary>
    public Task<ErpCustomerLookupResult> LookupCustomerAsync(int customerId, string companyCode, CancellationToken ct, string expectedSource = null)
        => _lookup.LookupCustomerAsync(customerId, companyCode, ct, expectedSource);

    /// <summary>Retry a due lookup only; stale revisions and obsolete ERP sources cannot be replayed.</summary>
    internal Task RetryLookupAsync(int mappingId, Guid revision, CancellationToken ct)
        => _lookup.RetryLookupAsync(mappingId, revision, ct);

    /// <summary>Cancel a queued read retry without clearing a review or uncertain write state.</summary>
    public Task CancelLookupRetryAsync(int mappingId, Guid revision, CancellationToken ct)
        => _lookup.CancelLookupRetryAsync(mappingId, revision, ct);

    /// <summary>Explicit, reviewed link. Existing candidates are never linked automatically by mobile alone.</summary>
    public async Task LinkCustomerAsync(int mappingId, Guid revision, string externalId, int reviewerId, CancellationToken ct)
    {
        if (reviewerId <= 0) throw new ErpIntegrationException("mapping_reviewer_required");
        _state.RequireIndependentUnitOfWork();
        var existing = await _state.ReadRowAsync(mappingId, ct);
        var initial = await _router.ResolveAsync(existing.CompanyCode, "Customers", ct);
        await using var lease = await _locks.AcquireAsync(ErpOperationLock.ProductsKey(existing.CompanyCode), ct);
        var c = await _state.CurrentAsync(initial, ct, existing.SourceCode);
        var row = await _state.CheckedRowAsync(mappingId, revision, ct);
        if (row.ErpCustomerId != null && !string.Equals(row.ErpCustomerId, externalId, StringComparison.Ordinal))
            throw new ErpIntegrationException("erp_customer_unlink_first");
        var identity = await _local.ReadAsync(row.CustomerId, ct);
        var provider = _state.Provider(c);
        var (mobile, national) = await ErpCustomerMappingState.FindCandidatesAsync(provider, c, identity, ct);
        var matches = await provider.FindCustomerByIdAsync(c, externalId, ct);
        if (matches.Count != 1 || !mobile.Any(x => x.ExternalId == matches[0].ExternalId) ||
            (!string.IsNullOrWhiteSpace(identity.NationalCode) && !national.Any(x => x.ExternalId == matches[0].ExternalId)))
            throw new ErpIntegrationException("erp_customer_identity_conflict");

        await _state.RequireUnchangedIdentityAsync(identity, ct);
        var ambiguous = mobile.Count > 1 || national.Count > 1;
        if (ambiguous && string.IsNullOrWhiteSpace(identity.NationalCode))
            throw new ErpIntegrationException("local_customer_national_code_required");
        await _state.CloseInterruptedLookupsAsync(row.Id, ct);
        await _state.CloseInterruptedCreationAsync(row.Id, ct);
        await _state.BindAsync(row, matches[0].ExternalId, matches[0].Code, ct);
        row.ApprovedAmbiguity = ambiguous;
        row.LastLookupUtc = DateTime.UtcNow;
        Reviewed(row, reviewerId);
        await _state.SaveAsync(row, ct);
    }

    /// <summary>Unlink locally only. A later write requires explicit reconciliation first.</summary>
    public async Task UnlinkCustomerAsync(int mappingId, Guid revision, int reviewerId, CancellationToken ct)
    {
        if (reviewerId <= 0) throw new ErpIntegrationException("mapping_reviewer_required");
        _state.RequireIndependentUnitOfWork();
        var existing = await _state.ReadRowAsync(mappingId, ct);
        await using var lease = await _locks.AcquireAsync(ErpOperationLock.ProductsKey(existing.CompanyCode), ct);
        var row = await _state.CheckedRowAsync(mappingId, revision, ct);
        if (row.Status == ErpCustomerSyncStatus.PendingCreation)
            throw new ErpIntegrationException("customer_write_reconciliation_required");
        if (row.ErpCustomerId == null)
            throw new ErpIntegrationException("erp_customer_not_linked");

        await _state.CloseInterruptedLookupsAsync(row.Id, ct);
        await _state.CloseInterruptedCreationAsync(row.Id, ct);
        row.ErpCustomerId = null;
        row.ErpCustomerCode = null;
        row.LastSyncedUtc = null;
        row.ApprovedAmbiguity = false;
        ErpCustomerMappingState.SetState(row, ErpCustomerSyncStatus.RequiresReview, "erp_customer_unlinked");
        Reviewed(row, reviewerId);
        await _state.SaveAsync(row, ct);
    }

    /// <summary>Only after an operator confirms upstream absence, allow a later explicit create.</summary>
    public async Task ConfirmNotCreatedAsync(int mappingId, Guid revision, int reviewerId, CancellationToken ct)
    {
        if (reviewerId <= 0) throw new ErpIntegrationException("mapping_reviewer_required");
        _state.RequireIndependentUnitOfWork();
        var existing = await _state.ReadRowAsync(mappingId, ct);
        var initial = await _router.ResolveAsync(existing.CompanyCode, "Customers", ct);
        await using var lease = await _locks.AcquireAsync(ErpOperationLock.ProductsKey(existing.CompanyCode), ct);
        var c = await _state.CurrentAsync(initial, ct, existing.SourceCode);
        var row = await _state.CheckedRowAsync(mappingId, revision, ct);
        if (row.ErpCustomerId != null || row.Status is not (ErpCustomerSyncStatus.RequiresReview or ErpCustomerSyncStatus.PendingCreation))
            throw new ErpIntegrationException("mapping_review_not_allowed");

        var identity = await _local.ReadAsync(row.CustomerId, ct);
        if (string.IsNullOrWhiteSpace(identity.NationalCode))
            throw new ErpIntegrationException("local_customer_national_code_required");
        var (mobile, national) = await ErpCustomerMappingState.FindCandidatesAsync(_state.Provider(c), c, identity, ct);
        if (mobile.Count != 0 || national.Count != 0)
            throw new ErpIntegrationException("erp_customer_already_exists");
        await _state.RequireUnchangedIdentityAsync(identity, ct);
        await _state.CloseInterruptedLookupsAsync(row.Id, ct);
        await _state.CloseInterruptedCreationAsync(row.Id, ct);
        row.LastLookupUtc = DateTime.UtcNow;
        Reviewed(row, reviewerId);
        row.ApprovedAmbiguity = false;
        ErpCustomerMappingState.SetState(row, ErpCustomerSyncStatus.NotFound, null);
        await _state.SaveAsync(row, ct);
    }

    /// <summary>
    /// Explicit future checkout entry point. Returns a verified existing mapping or creates once after a successful no-match check.
    /// No consumer or public endpoint invokes it in this phase.
    /// </summary>
    public Task<ErpCustomerMapping> EnsureCustomerAsync(int customerId, string companyCode, ErpCustomerWriteRequest request, CancellationToken ct)
        => _registration.EnsureCustomerAsync(customerId, companyCode, request, ct);

    /// <summary>
    /// Prepare a customer relationship for a future purchase. A null creation request checks the
    /// relationship without an ERP write; a non-null request explicitly permits creation if absent.
    /// The caller must supply server-resolved customer, company and source, in a clean independent scope.
    /// This does not authorize an order, evaluate commercial eligibility or reserve an ERP identity.
    /// </summary>
    public Task<ErpPurchaseCustomerResult> PrepareForPurchaseAsync(int customerId, string companyCode,
        string expectedSource, ErpCustomerWriteRequest creationRequest, CancellationToken ct)
        => _registration.PrepareForPurchaseAsync(customerId, companyCode, expectedSource, creationRequest, ct);

    private static void Reviewed(ErpCustomerMapping row, int reviewerId)
    {
        row.ReviewedByCustomerId = reviewerId;
        row.ReviewedOnUtc = DateTime.UtcNow;
    }
}
