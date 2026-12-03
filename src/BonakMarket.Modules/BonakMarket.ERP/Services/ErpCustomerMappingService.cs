using Microsoft.EntityFrameworkCore;
using BonakMarket.Collections;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;

namespace BonakMarket.ERP.Services;

/// <summary>Manages local-to-ERP relationships. Only trusted application code may call this service.</summary>
public sealed class ErpCustomerMappingService
{
    private readonly SmartDbContext _db;
    private readonly ErpOperationRouter _router;
    private readonly ErpProviderResolver _providers;
    private readonly ErpOperationLock _locks;
    private readonly ErpLocalCustomerReader _local;

    public ErpCustomerMappingService(SmartDbContext db, ErpOperationRouter router, ErpProviderResolver providers,
        ErpOperationLock locks, ErpLocalCustomerReader local)
    {
        _db = db;
        _router = router;
        _providers = providers;
        _locks = locks;
        _local = local;
    }

    /// <summary>Returns the relationship in the current configured source, never in another source.</summary>
    public async Task<ErpCustomerMapping> FindMappingAsync(int customerId, string companyCode, CancellationToken ct)
    {
        await _local.ReadAsync(customerId, ct);
        var (_, c) = await _router.ResolveAsync(companyCode, "Customers", ct);
        return await Query(c, customerId).AsNoTracking().SingleOrDefaultAsync(ct);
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
    public async Task<ErpCustomerProfilePreview> GetProfilePreviewAsync(int customerId, string companyCode, CancellationToken ct,
        string expectedSource = null, Guid? expectedRevision = null)
    {
        if (customerId <= 0 || string.IsNullOrWhiteSpace(companyCode))
            throw new ErpIntegrationException("invalid_mapping_request");

        RequireIndependentUnitOfWork();
        var initial = await _router.ResolveAsync(companyCode, "Customers", ct);
        await using var lease = await _locks.AcquireAsync(ErpOperationLock.ProductsKey(initial.Route.CompanyCode), ct);
        var c = await CurrentAsync(initial, ct, expectedSource);
        var row = await Query(c, customerId).AsNoTracking().SingleOrDefaultAsync(ct);
        if (row == null || row.Status != ErpCustomerSyncStatus.Linked || string.IsNullOrWhiteSpace(row.ErpCustomerId))
            throw new ErpIntegrationException("erp_profile_link_required");
        if (expectedRevision.HasValue && row.Revision != expectedRevision.Value)
            throw new ErpIntegrationException("mapping_changed_reload");

        var identity = await _local.ReadAsync(customerId, ct);
        var nationalCode = NationalCodeValidator.Normalize(identity.NationalCode);
        // A verified phone alone is insufficient to disclose an existing ERP profile.
        if (nationalCode == null || !NationalCodeValidator.IsValid(nationalCode))
            throw new ErpIntegrationException("erp_profile_national_code_required");

        var provider = Provider(c);
        var (mobile, national) = await FindCandidatesAsync(provider, c, identity, ct);
        if (!MatchesLinked(row, mobile, national, identity))
            throw new ErpIntegrationException("erp_customer_identity_conflict");

        var matches = await provider.FindCustomerByIdAsync(c, row.ErpCustomerId, ct);
        if (matches.Count != 1 || matches[0].ExternalId != row.ErpCustomerId ||
            NationalCodeValidator.Normalize(matches[0].NationalCode) != nationalCode ||
            !string.Equals(matches[0].Mobile?.Trim(), mobile.Single(x => x.ExternalId == row.ErpCustomerId).Mobile?.Trim(), StringComparison.Ordinal))
            throw new ErpIntegrationException("erp_customer_identity_conflict");

        var preview = await ErpCustomerProfileProjector.ProjectAsync(_db, row, identity, matches[0], ct);
        await RequireUnchangedIdentityAsync(identity, ct);
        return preview;
    }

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
    public async Task<ErpCustomerLookupResult> LookupCustomerAsync(int customerId, string companyCode, CancellationToken ct, string expectedSource = null)
    {
        RequireIndependentUnitOfWork();
        var initial = await _router.ResolveAsync(companyCode, "Customers", ct);
        await using var lease = await _locks.AcquireAsync(ErpOperationLock.ProductsKey(initial.Route.CompanyCode), ct);
        var c = await CurrentAsync(initial, ct, expectedSource);
        var identity = await _local.ReadAsync(customerId, ct);
        var row = await GetOrCreateAsync(c, customerId, ct);
        return await ExecuteLookupAsync(c, row, identity, false, ct);
    }

    /// <summary>Retry a due lookup only; stale revisions and obsolete ERP sources cannot be replayed.</summary>
    internal async Task RetryLookupAsync(int mappingId, Guid revision, CancellationToken ct)
    {
        RequireIndependentUnitOfWork();
        var existing = await _db.Set<ErpCustomerMapping>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == mappingId, ct);
        if (existing == null) return;
        await using var lease = await _locks.AcquireAsync(ErpOperationLock.ProductsKey(existing.CompanyCode), ct);
        var row = await _db.Set<ErpCustomerMapping>().SingleOrDefaultAsync(x => x.Id == mappingId, ct);
        if (row == null || row.Revision != revision || row.NextLookupRetryUtc == null || row.NextLookupRetryUtc > DateTime.UtcNow)
            return;

        if (row.Status is ErpCustomerSyncStatus.RequiresReview or ErpCustomerSyncStatus.PendingCreation)
        {
            row.NextLookupRetryUtc = null;
            await SaveAsync(row, ct);
            return;
        }

        await CloseInterruptedLookupsAsync(row.Id, ct);
        if (row.LookupAttemptCount >= ErpCustomerRetryPolicy.MaxAttempts)
        {
            SetState(row, ErpCustomerSyncStatus.Failed, "lookup_retry_exhausted");
            await SaveAsync(row, ct);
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
            SetState(row, ErpCustomerSyncStatus.Failed, ErpCustomerRetryPolicy.SafeCode(ex));
            await SaveAsync(row, ct);
            return;
        }

        await ExecuteLookupAsync(c, row, identity, true, ct);
    }

    /// <summary>Cancel a queued read retry without clearing a review or uncertain write state.</summary>
    public async Task CancelLookupRetryAsync(int mappingId, Guid revision, CancellationToken ct)
    {
        RequireIndependentUnitOfWork();
        var existing = await ReadRowAsync(mappingId, ct);
        await using var lease = await _locks.AcquireAsync(ErpOperationLock.ProductsKey(existing.CompanyCode), ct);
        var row = await CheckedRowAsync(mappingId, revision, ct);
        if (!row.NextLookupRetryUtc.HasValue) return;
        var interrupted = await CloseInterruptedLookupsAsync(row.Id, ct);
        if (interrupted > 0 && row.Status is not (ErpCustomerSyncStatus.RequiresReview or ErpCustomerSyncStatus.PendingCreation))
            SetState(row, ErpCustomerSyncStatus.Failed, "lookup_retry_cancelled");
        row.NextLookupRetryUtc = null;
        await SaveAsync(row, ct);
    }

    private async Task<ErpCustomerLookupResult> ExecuteLookupAsync(ErpConnection c, ErpCustomerMapping row,
        ErpLocalCustomerIdentity identity, bool retry, CancellationToken ct)
    {
        await CloseInterruptedLookupsAsync(row.Id, ct);
        if (row.Status == ErpCustomerSyncStatus.PendingCreation)
            await CloseInterruptedCreationAsync(row.Id, ct);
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
        await SaveAsync(row, ct, run);

        try
        {
            var provider = Provider(c);
            var (mobile, national) = await FindCandidatesAsync(provider, c, identity, ct);
            var candidates = mobile.Concat(national).DistinctBy(x => x.ExternalId).ToArray();
            row.LastLookupUtc = DateTime.UtcNow;
            await RequireUnchangedIdentityAsync(identity, ct);

            if (row.Status == ErpCustomerSyncStatus.PendingCreation)
                SetState(row, ErpCustomerSyncStatus.RequiresReview, "customer_write_outcome_unknown");
            else if (row.Status == ErpCustomerSyncStatus.RequiresReview)
                SetState(row, row.Status, row.LastErrorCode);
            else if (row.ErpCustomerId != null)
            {
                if (MatchesLinked(row, mobile, national, identity))
                {
                    row.LastSyncedUtc = DateTime.UtcNow;
                    SetState(row, ErpCustomerSyncStatus.Linked, null);
                }
                else
                    SetState(row, ErpCustomerSyncStatus.RequiresReview, "erp_customer_identity_conflict");
            }
            else if (candidates.Length == 0)
                SetState(row, ErpCustomerSyncStatus.NotFound, null);
            else
                SetState(row, ErpCustomerSyncStatus.RequiresReview, candidates.Length > 1 || mobile.Count > 1 || national.Count > 1
                    ? "erp_customer_ambiguous" : "erp_customer_review_required");

            run.Status = "Succeeded";
            run.Rows = candidates.Length;
            run.FinishedUtc = DateTime.UtcNow;
            await SaveAsync(row, ct, run);
            return new ErpCustomerLookupResult(row, candidates);
        }
        catch (Exception ex) when (ex is not ErpIntegrationException { Code: "mapping_changed_reload" or "mapping_persistence_failed" or "erp_independent_unit_of_work_required" })
        {
            var code = ErpCustomerRetryPolicy.SafeCode(ex);
            var review = row.Status is ErpCustomerSyncStatus.RequiresReview or ErpCustomerSyncStatus.PendingCreation;
            SetState(row, review ? ErpCustomerSyncStatus.RequiresReview : ErpCustomerSyncStatus.Failed,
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
            try { await SaveAsync(row, cleanup.Token, run); }
            catch { /* The durable running record and recovery deadline survive a failed cleanup. */ }
            throw;
        }
    }

    private Task<int> CloseInterruptedLookupsAsync(int mappingId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return _db.Set<ErpSyncRun>().Where(x => x.CustomerMappingId == mappingId &&
                x.Operation == "CustomerLookup" && x.Status == "Running")
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, "Interrupted")
                .SetProperty(x => x.ErrorCode, "previous_execution_interrupted")
                .SetProperty(x => x.FinishedUtc, (DateTime?)now), ct);
    }

    private Task<int> CloseInterruptedCreationAsync(int mappingId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return _db.Set<ErpSyncRun>().Where(x => x.CustomerMappingId == mappingId &&
                x.Operation == "CustomerCreate" && x.Status == "Running")
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, "RequiresReview")
                .SetProperty(x => x.ErrorCode, "customer_write_outcome_unknown")
                .SetProperty(x => x.FinishedUtc, (DateTime?)now), ct);
    }

    /// <summary>Explicit, reviewed link. Existing candidates are never linked automatically by mobile alone.</summary>
    public async Task LinkCustomerAsync(int mappingId, Guid revision, string externalId, int reviewerId, CancellationToken ct)
    {
        if (reviewerId <= 0) throw new ErpIntegrationException("mapping_reviewer_required");
        RequireIndependentUnitOfWork();
        var existing = await ReadRowAsync(mappingId, ct);
        var initial = await _router.ResolveAsync(existing.CompanyCode, "Customers", ct);
        await using var lease = await _locks.AcquireAsync(ErpOperationLock.ProductsKey(existing.CompanyCode), ct);
        var c = await CurrentAsync(initial, ct, existing.SourceCode);
        var row = await CheckedRowAsync(mappingId, revision, ct);
        if (row.ErpCustomerId != null && !string.Equals(row.ErpCustomerId, externalId, StringComparison.Ordinal))
            throw new ErpIntegrationException("erp_customer_unlink_first");
        var identity = await _local.ReadAsync(row.CustomerId, ct);
        var provider = Provider(c);
        var (mobile, national) = await FindCandidatesAsync(provider, c, identity, ct);
        var matches = await provider.FindCustomerByIdAsync(c, externalId, ct);
        if (matches.Count != 1 || !mobile.Any(x => x.ExternalId == matches[0].ExternalId) ||
            (!string.IsNullOrWhiteSpace(identity.NationalCode) && !national.Any(x => x.ExternalId == matches[0].ExternalId)))
            throw new ErpIntegrationException("erp_customer_identity_conflict");

        await RequireUnchangedIdentityAsync(identity, ct);
        var ambiguous = mobile.Count > 1 || national.Count > 1;
        if (ambiguous && string.IsNullOrWhiteSpace(identity.NationalCode))
            throw new ErpIntegrationException("local_customer_national_code_required");
        await CloseInterruptedLookupsAsync(row.Id, ct);
        await CloseInterruptedCreationAsync(row.Id, ct);
        await BindAsync(row, matches[0].ExternalId, matches[0].Code, ct);
        row.ApprovedAmbiguity = ambiguous;
        row.LastLookupUtc = DateTime.UtcNow;
        Reviewed(row, reviewerId);
        await SaveAsync(row, ct);
    }

    /// <summary>Unlink locally only. A later write requires explicit reconciliation first.</summary>
    public async Task UnlinkCustomerAsync(int mappingId, Guid revision, int reviewerId, CancellationToken ct)
    {
        if (reviewerId <= 0) throw new ErpIntegrationException("mapping_reviewer_required");
        RequireIndependentUnitOfWork();
        var existing = await ReadRowAsync(mappingId, ct);
        await using var lease = await _locks.AcquireAsync(ErpOperationLock.ProductsKey(existing.CompanyCode), ct);
        var row = await CheckedRowAsync(mappingId, revision, ct);
        if (row.Status == ErpCustomerSyncStatus.PendingCreation)
            throw new ErpIntegrationException("customer_write_reconciliation_required");
        if (row.ErpCustomerId == null)
            throw new ErpIntegrationException("erp_customer_not_linked");

        await CloseInterruptedLookupsAsync(row.Id, ct);
        await CloseInterruptedCreationAsync(row.Id, ct);
        row.ErpCustomerId = null;
        row.ErpCustomerCode = null;
        row.LastSyncedUtc = null;
        row.ApprovedAmbiguity = false;
        SetState(row, ErpCustomerSyncStatus.RequiresReview, "erp_customer_unlinked");
        Reviewed(row, reviewerId);
        await SaveAsync(row, ct);
    }

    /// <summary>Only after an operator confirms upstream absence, allow a later explicit create.</summary>
    public async Task ConfirmNotCreatedAsync(int mappingId, Guid revision, int reviewerId, CancellationToken ct)
    {
        if (reviewerId <= 0) throw new ErpIntegrationException("mapping_reviewer_required");
        RequireIndependentUnitOfWork();
        var existing = await ReadRowAsync(mappingId, ct);
        var initial = await _router.ResolveAsync(existing.CompanyCode, "Customers", ct);
        await using var lease = await _locks.AcquireAsync(ErpOperationLock.ProductsKey(existing.CompanyCode), ct);
        var c = await CurrentAsync(initial, ct, existing.SourceCode);
        var row = await CheckedRowAsync(mappingId, revision, ct);
        if (row.ErpCustomerId != null || row.Status is not (ErpCustomerSyncStatus.RequiresReview or ErpCustomerSyncStatus.PendingCreation))
            throw new ErpIntegrationException("mapping_review_not_allowed");

        var identity = await _local.ReadAsync(row.CustomerId, ct);
        if (string.IsNullOrWhiteSpace(identity.NationalCode))
            throw new ErpIntegrationException("local_customer_national_code_required");
        var (mobile, national) = await FindCandidatesAsync(Provider(c), c, identity, ct);
        if (mobile.Count != 0 || national.Count != 0)
            throw new ErpIntegrationException("erp_customer_already_exists");
        await RequireUnchangedIdentityAsync(identity, ct);
        await CloseInterruptedLookupsAsync(row.Id, ct);
        await CloseInterruptedCreationAsync(row.Id, ct);
        row.LastLookupUtc = DateTime.UtcNow;
        Reviewed(row, reviewerId);
        row.ApprovedAmbiguity = false;
        SetState(row, ErpCustomerSyncStatus.NotFound, null);
        await SaveAsync(row, ct);
    }

    /// <summary>
    /// Explicit future checkout entry point. Returns a verified existing mapping or creates once after a successful no-match check.
    /// No consumer or public endpoint invokes it in this phase.
    /// </summary>
    public Task<ErpCustomerMapping> EnsureCustomerAsync(int customerId, string companyCode, ErpCustomerWriteRequest request, CancellationToken ct)
        => EnsureCustomerCoreAsync(customerId, companyCode, request, null, false, ct);

    /// <summary>
    /// Prepare a customer relationship for a future purchase. A null creation request checks the
    /// relationship without an ERP write; a non-null request explicitly permits creation if absent.
    /// The caller must supply server-resolved customer, company and source, in a clean independent scope.
    /// This does not authorize an order, evaluate commercial eligibility or reserve an ERP identity.
    /// </summary>
    public async Task<ErpPurchaseCustomerResult> PrepareForPurchaseAsync(int customerId, string companyCode,
        string expectedSource, ErpCustomerWriteRequest creationRequest, CancellationToken ct)
    {
        if (customerId <= 0 || string.IsNullOrWhiteSpace(companyCode) || companyCode.Length > 80 ||
            string.IsNullOrWhiteSpace(expectedSource) || expectedSource.Length > 80)
            throw new ArgumentException("A valid customer, company and ERP source are required.");

        ct.ThrowIfCancellationRequested();
        try
        {
            var row = await EnsureCustomerCoreAsync(customerId, companyCode.Trim(), creationRequest,
                expectedSource.Trim(), true, ct);
            if (row.Status == ErpCustomerSyncStatus.NotFound)
                return new(ErpPurchaseCustomerStatus.CreationDataRequired, "erp_customer_creation_data_required", null);

            // Never disclose a relationship as usable unless it has just been verified.
            if (row.Status != ErpCustomerSyncStatus.Linked || !row.LastSyncedUtc.HasValue ||
                string.IsNullOrWhiteSpace(row.ErpCustomerId) || string.IsNullOrWhiteSpace(row.ErpCustomerCode))
                return new(ErpPurchaseCustomerStatus.Blocked, "erp_customer_not_linked", null);

            return new(ErpPurchaseCustomerStatus.Linked, null,
                new ErpPurchaseCustomerLink(row.CustomerId, row.Id, row.CompanyCode, row.SourceCode,
                    row.ErpCustomerId, row.ErpCustomerCode, row.Revision, row.LastSyncedUtc.Value));
        }
        catch (ErpIntegrationException ex) when (ex.Code != "erp_independent_unit_of_work_required")
        {
            ct.ThrowIfCancellationRequested();
            return new(PurchaseFailureStatus(ex.Code), ErpCustomerRetryPolicy.SafeCode(ex), null);
        }
    }

    private static ErpPurchaseCustomerStatus PurchaseFailureStatus(string code) => code switch
    {
        "local_customer_profile_incomplete" or "verified_phone_required" => ErpPurchaseCustomerStatus.ProfileRequired,
        "customer_write_reconciliation_required" or "erp_customer_identity_conflict" or
        "erp_customer_review_required" or "erp_customer_ambiguous" or "erp_customer_already_linked" or
        "customer_write_outcome_unknown" or "erp_customer_write_rejected" => ErpPurchaseCustomerStatus.ReviewRequired,
        "invalid_customer_write_field" or "invalid_customer_coordinate" or
        "customer_identity_required" => ErpPurchaseCustomerStatus.CreationDataRequired,
        "operation_not_configured" or "connection_disabled" or "operation_connection_mismatch" or
        "unsupported_provider_operation" or "connection_company_mismatch" or "verified_phone_service_unavailable" or
        "erp_customer_writes_disabled" => ErpPurchaseCustomerStatus.ConfigurationRequired,
        "operation_already_running" or "mapping_changed_reload" or "local_customer_changed" => ErpPurchaseCustomerStatus.Busy,
        _ when ErpCustomerRetryPolicy.IsTransient(code) => ErpPurchaseCustomerStatus.Unavailable,
        _ => ErpPurchaseCustomerStatus.Blocked
    };

    private async Task<ErpCustomerMapping> EnsureCustomerCoreAsync(int customerId, string companyCode,
        ErpCustomerWriteRequest request, string expectedSource, bool allowMissingCreationData, CancellationToken ct)
    {
        RequireIndependentUnitOfWork();
        var initial = await _router.ResolveAsync(companyCode, "Customers", ct);
        await using var lease = await _locks.AcquireAsync(ErpOperationLock.ProductsKey(initial.Route.CompanyCode), ct);
        var c = await CurrentAsync(initial, ct, expectedSource);
        var identity = await _local.ReadAsync(customerId, ct);
        if (identity.ProfileIncomplete || string.IsNullOrWhiteSpace(identity.NationalCode) ||
            !NationalCodeValidator.IsValid(identity.NationalCode))
            throw new ErpIntegrationException("local_customer_profile_incomplete");

        var row = await GetOrCreateAsync(c, customerId, ct);
        if (row.Status is ErpCustomerSyncStatus.PendingCreation or ErpCustomerSyncStatus.RequiresReview)
            throw new ErpIntegrationException("customer_write_reconciliation_required");

        await CloseInterruptedLookupsAsync(row.Id, ct);
        var provider = Provider(c);
        IReadOnlyList<ErpCustomer> mobile;
        IReadOnlyList<ErpCustomer> national;
        try
        {
            (mobile, national) = await FindCandidatesAsync(provider, c, identity, ct);
            row.LastLookupUtc = DateTime.UtcNow;
            await RequireUnchangedIdentityAsync(identity, ct);
        }
        catch (ErpIntegrationException ex)
        {
            await RecordReadFailureAsync(row, ex.Code, ct);
            throw;
        }

        if (row.ErpCustomerId != null)
        {
            if (!MatchesLinked(row, mobile, national, identity))
            {
                SetState(row, ErpCustomerSyncStatus.RequiresReview, "erp_customer_identity_conflict");
                await SaveAsync(row, ct);
                throw new ErpIntegrationException("erp_customer_identity_conflict");
            }
            // Both current identity lookups must agree on the external code. Never return a stale code.
            var mobileMatch = mobile.Single(x => x.ExternalId == row.ErpCustomerId);
            var nationalMatch = national.Single(x => x.ExternalId == row.ErpCustomerId);
            if (string.IsNullOrWhiteSpace(mobileMatch.Code) || mobileMatch.Code.Length > 150 ||
                !string.Equals(mobileMatch.Code, nationalMatch.Code, StringComparison.Ordinal))
            {
                SetState(row, ErpCustomerSyncStatus.RequiresReview, "erp_customer_identity_conflict");
                await SaveAsync(row, ct);
                throw new ErpIntegrationException("erp_customer_identity_conflict");
            }

            row.ErpCustomerCode = mobileMatch.Code;
            row.LastSyncedUtc = DateTime.UtcNow;
            SetState(row, ErpCustomerSyncStatus.Linked, null);
            await SaveAsync(row, ct);
            return row;
        }

        if (mobile.Count != 0 || national.Count != 0)
        {
            SetState(row, ErpCustomerSyncStatus.RequiresReview, "erp_customer_review_required");
            await SaveAsync(row, ct);
            throw new ErpIntegrationException("erp_customer_review_required");
        }

        if (request == null && allowMissingCreationData)
        {
            SetState(row, ErpCustomerSyncStatus.NotFound, null);
            await SaveAsync(row, ct);
            return row;
        }

        ArgumentNullException.ThrowIfNull(request);
        var createRequest = request with
        {
            ReferenceCode = row.ReferenceCode,
            Mobile = identity.Mobile,
            NationalCode = identity.NationalCode,
            FirstName = identity.FirstName,
            LastName = identity.LastName
        };
        try
        {
            provider.ValidateCustomerCreation(c, createRequest);
        }
        catch (ErpIntegrationException ex)
        {
            await RecordReadFailureAsync(row, ex.Code, ct);
            throw;
        }

        // Persist intent before network submission. If the process crashes, the next call cannot replay it.
        SetState(row, ErpCustomerSyncStatus.PendingCreation, null);
        var createRun = new ErpSyncRun
        {
            ConnectionId = c.Id, Operation = "CustomerCreate", Status = "Running",
            StartedUtc = DateTime.UtcNow, CorrelationId = Guid.NewGuid(), CustomerMappingId = row.Id
        };
        _db.Set<ErpSyncRun>().Add(createRun);
        await SaveAsync(row, ct, createRun);
        try
        {
            var result = await provider.CreateCustomerAsync(c, createRequest, ct);

            if (result.Status != ErpCustomerWriteStatus.Succeeded)
                throw new ErpIntegrationException(result.Status == ErpCustomerWriteStatus.Rejected
                    ? "erp_customer_write_rejected" : "customer_write_outcome_unknown");

            // Read back the returned ID and both identity keys before accepting the relationship.
            var created = await provider.FindCustomerByIdAsync(c, result.ExternalId, ct);
            var (createdMobile, createdNational) = await FindCandidatesAsync(provider, c, identity, ct);
            if (created.Count != 1 || created[0].ExternalId != result.ExternalId || created[0].Code != result.Code ||
                createdMobile.Count != 1 || createdNational.Count != 1 ||
                createdMobile[0].ExternalId != result.ExternalId || createdNational[0].ExternalId != result.ExternalId ||
                createdMobile[0].Code != result.Code || createdNational[0].Code != result.Code)
                throw new ErpIntegrationException("customer_write_outcome_unknown");

            await RequireUnchangedIdentityAsync(identity, ct);
            await BindAsync(row, result.ExternalId, result.Code, ct);
            row.ApprovedAmbiguity = false;
            createRun.Status = "Succeeded";
            createRun.Rows = 1;
            createRun.FinishedUtc = DateTime.UtcNow;
            await SaveAsync(row, ct, createRun);
            return row;
        }
        catch (Exception ex)
        {
            // The durable PendingCreation row is the fallback if this update itself fails.
            // Never clear pending state on an ambiguous transport failure or process interruption.
            _db.Entry(row).State = EntityState.Detached;
            _db.Entry(createRun).State = EntityState.Detached;
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                var persisted = await _db.Set<ErpCustomerMapping>().SingleAsync(x => x.Id == row.Id, cleanup.Token);
                if (persisted.Status == ErpCustomerSyncStatus.PendingCreation)
                {
                    var code = ex is ErpIntegrationException ? ErpCustomerRetryPolicy.SafeCode(ex) : "customer_write_outcome_unknown";
                    var persistedRun = await _db.Set<ErpSyncRun>().SingleAsync(x => x.Id == createRun.Id, cleanup.Token);
                    persistedRun.Status = "RequiresReview";
                    persistedRun.ErrorCode = code;
                    persistedRun.FinishedUtc = DateTime.UtcNow;
                    SetState(persisted, ErpCustomerSyncStatus.RequiresReview, code);
                    await SaveAsync(persisted, cleanup.Token, persistedRun);
                }
            }
            catch { /* Leave persisted intent for reconciliation. */ }

            // After durable intent, even a transient read-back or persistence failure must
            // never be advertised as an ordinary retryable pre-submission error.
            if (ex is OperationCanceledException && ct.IsCancellationRequested)
                throw;
            if (ex is ErpIntegrationException { Code: "erp_customer_write_rejected" or "customer_write_outcome_unknown" })
                throw;
            throw new ErpIntegrationException("customer_write_outcome_unknown");
        }
    }

    private IQueryable<ErpCustomerMapping> Query(ErpConnection c, int customerId)
        => _db.Set<ErpCustomerMapping>().Where(x => x.CustomerId == customerId && x.CompanyCode == c.CompanyCode && x.SourceCode == c.SourceCode);

    private IErpCustomerProvider Provider(ErpConnection c) => _providers.Resolve<IErpCustomerProvider>(c.Provider);

    private async Task<ErpConnection> CurrentAsync((ErpOperationConfiguration Route, ErpConnection Connection) initial,
        CancellationToken ct, string expectedSource = null)
    {
        var current = await _router.ResolveAsync(initial.Route.CompanyCode, "Customers", ct);
        if (current.Route.Revision != initial.Route.Revision || current.Connection.Id != initial.Connection.Id ||
            current.Connection.ConfigurationVersion != initial.Connection.ConfigurationVersion ||
            (expectedSource != null && !string.Equals(expectedSource, current.Connection.SourceCode, StringComparison.OrdinalIgnoreCase)))
            throw new ErpIntegrationException("operation_connection_mismatch");
        return current.Connection;
    }

    private async Task<ErpCustomerMapping> GetOrCreateAsync(ErpConnection c, int customerId, CancellationToken ct)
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

    private async Task<ErpCustomerMapping> ReadRowAsync(int id, CancellationToken ct)
        => await _db.Set<ErpCustomerMapping>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new ErpIntegrationException("mapping_not_found");

    private async Task<ErpCustomerMapping> CheckedRowAsync(int id, Guid revision, CancellationToken ct)
    {
        var row = await _db.Set<ErpCustomerMapping>().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new ErpIntegrationException("mapping_not_found");
        if (row.Revision != revision) throw new ErpIntegrationException("mapping_changed_reload");
        return row;
    }

    private static async Task<(IReadOnlyList<ErpCustomer> Mobile, IReadOnlyList<ErpCustomer> National)> FindCandidatesAsync(
        IErpCustomerProvider provider, ErpConnection c, ErpLocalCustomerIdentity identity, CancellationToken ct)
    {
        var mobile = await provider.FindCustomerByMobileAsync(c, identity.Mobile, ct);
        var national = string.IsNullOrWhiteSpace(identity.NationalCode)
            ? Array.Empty<ErpCustomer>()
            : await provider.FindCustomerByNationalCodeAsync(c, identity.NationalCode, ct);
        return (mobile, national);
    }

    private static bool MatchesLinked(ErpCustomerMapping row, IReadOnlyList<ErpCustomer> mobile,
        IReadOnlyList<ErpCustomer> national, ErpLocalCustomerIdentity identity)
    {
        if (row.ApprovedAmbiguity)
            return !string.IsNullOrWhiteSpace(identity.NationalCode) &&
                mobile.Count(x => x.ExternalId == row.ErpCustomerId) == 1 && national.Count(x => x.ExternalId == row.ErpCustomerId) == 1;

        return mobile.Count == 1 && mobile[0].ExternalId == row.ErpCustomerId &&
            (string.IsNullOrWhiteSpace(identity.NationalCode) || (national.Count == 1 && national[0].ExternalId == row.ErpCustomerId));
    }

    private async Task RequireUnchangedIdentityAsync(ErpLocalCustomerIdentity identity, CancellationToken ct)
    {
        if (await _local.ReadAsync(identity.Id, ct) != identity)
            throw new ErpIntegrationException("local_customer_changed");
    }

    private async Task BindAsync(ErpCustomerMapping row, string externalId, string code, CancellationToken ct)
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

    private static void Reviewed(ErpCustomerMapping row, int reviewerId)
    {
        row.ReviewedByCustomerId = reviewerId;
        row.ReviewedOnUtc = DateTime.UtcNow;
    }

    private static void SetState(ErpCustomerMapping row, ErpCustomerSyncStatus status, string error)
    {
        row.Status = status;
        row.LastErrorCode = error;
        row.NextLookupRetryUtc = null;
    }

    private async Task RecordReadFailureAsync(ErpCustomerMapping row, string code, CancellationToken ct)
    {
        var review = row.Status is ErpCustomerSyncStatus.RequiresReview or ErpCustomerSyncStatus.PendingCreation;
        SetState(row, review ? ErpCustomerSyncStatus.RequiresReview : ErpCustomerSyncStatus.Failed,
            review ? row.LastErrorCode ?? "customer_write_outcome_unknown" : code);
        await SaveAsync(row, ct);
    }

    private async Task SaveAsync(ErpCustomerMapping row, CancellationToken ct, ErpSyncRun run = null)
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

    private void RequireIndependentUnitOfWork()
    {
        if (_db.Database.CurrentTransaction != null || System.Transactions.Transaction.Current != null || _db.ChangeTracker.HasChanges())
            throw new ErpIntegrationException("erp_independent_unit_of_work_required");

        // A caller may use the same scope again. Read the mapping afresh under the company lock.
        foreach (var entry in _db.ChangeTracker.Entries().Where(x => x.Entity is ErpCustomerMapping || x.Entity is ErpSyncRun).ToArray())
            entry.State = EntityState.Detached;
    }
}
