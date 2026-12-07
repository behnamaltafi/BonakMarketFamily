using Microsoft.EntityFrameworkCore;
using BonakMarket.Collections;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;

namespace BonakMarket.ERP.Services;

/// <summary>Verifies existing relationships and coordinates durable, explicitly permitted ERP customer creation.</summary>
public sealed class ErpCustomerRegistrationService(SmartDbContext _db, ErpOperationRouter _router,
    ErpOperationLock _locks, ErpLocalCustomerReader _local, ErpCustomerMappingState _state)
{
    /// <summary>
    /// Explicit future checkout entry point. Returns a verified existing mapping or creates once after a successful no-match check.
    /// No consumer or public endpoint invokes it in this phase.
    /// </summary>
    internal Task<ErpCustomerMapping> EnsureCustomerAsync(int customerId, string companyCode, ErpCustomerWriteRequest request, CancellationToken ct)
        => EnsureCustomerCoreAsync(customerId, companyCode, request, null, false, ct);

    /// <summary>
    /// Prepare a customer relationship for a future purchase. A null creation request checks the
    /// relationship without an ERP write; a non-null request explicitly permits creation if absent.
    /// The caller must supply server-resolved customer, company and source, in a clean independent scope.
    /// This does not authorize an order, evaluate commercial eligibility or reserve an ERP identity.
    /// </summary>
    internal async Task<ErpPurchaseCustomerResult> PrepareForPurchaseAsync(int customerId, string companyCode,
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
        _state.RequireIndependentUnitOfWork();
        var initial = await _router.ResolveAsync(companyCode, "Customers", ct);
        await using var lease = await _locks.AcquireAsync(ErpOperationLock.ProductsKey(initial.Route.CompanyCode), ct);
        var c = await _state.CurrentAsync(initial, ct, expectedSource);
        var identity = await _local.ReadAsync(customerId, ct);
        if (identity.ProfileIncomplete || string.IsNullOrWhiteSpace(identity.NationalCode) ||
            !NationalCodeValidator.IsValid(identity.NationalCode))
            throw new ErpIntegrationException("local_customer_profile_incomplete");

        var row = await _state.GetOrCreateAsync(c, customerId, ct);
        if (row.Status is ErpCustomerSyncStatus.PendingCreation or ErpCustomerSyncStatus.RequiresReview)
            throw new ErpIntegrationException("customer_write_reconciliation_required");

        await _state.CloseInterruptedLookupsAsync(row.Id, ct);
        var provider = _state.Provider(c);
        IReadOnlyList<ErpCustomer> mobile;
        IReadOnlyList<ErpCustomer> national;
        try
        {
            (mobile, national) = await ErpCustomerMappingState.FindCandidatesAsync(provider, c, identity, ct);
            row.LastLookupUtc = DateTime.UtcNow;
            await _state.RequireUnchangedIdentityAsync(identity, ct);
        }
        catch (ErpIntegrationException ex)
        {
            await RecordReadFailureAsync(row, ex.Code, ct);
            throw;
        }

        if (row.ErpCustomerId != null)
        {
            if (!ErpCustomerMappingState.MatchesLinked(row, mobile, national, identity))
            {
                ErpCustomerMappingState.SetState(row, ErpCustomerSyncStatus.RequiresReview, "erp_customer_identity_conflict");
                await _state.SaveAsync(row, ct);
                throw new ErpIntegrationException("erp_customer_identity_conflict");
            }
            // Both current identity lookups must agree on the external code. Never return a stale code.
            var mobileMatch = mobile.Single(x => x.ExternalId == row.ErpCustomerId);
            var nationalMatch = national.Single(x => x.ExternalId == row.ErpCustomerId);
            if (string.IsNullOrWhiteSpace(mobileMatch.Code) || mobileMatch.Code.Length > 150 ||
                !string.Equals(mobileMatch.Code, nationalMatch.Code, StringComparison.Ordinal))
            {
                ErpCustomerMappingState.SetState(row, ErpCustomerSyncStatus.RequiresReview, "erp_customer_identity_conflict");
                await _state.SaveAsync(row, ct);
                throw new ErpIntegrationException("erp_customer_identity_conflict");
            }

            row.ErpCustomerCode = mobileMatch.Code;
            row.LastSyncedUtc = DateTime.UtcNow;
            ErpCustomerMappingState.SetState(row, ErpCustomerSyncStatus.Linked, null);
            await _state.SaveAsync(row, ct);
            return row;
        }

        if (mobile.Count != 0 || national.Count != 0)
        {
            ErpCustomerMappingState.SetState(row, ErpCustomerSyncStatus.RequiresReview, "erp_customer_review_required");
            await _state.SaveAsync(row, ct);
            throw new ErpIntegrationException("erp_customer_review_required");
        }

        if (request == null && allowMissingCreationData)
        {
            ErpCustomerMappingState.SetState(row, ErpCustomerSyncStatus.NotFound, null);
            await _state.SaveAsync(row, ct);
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
        ErpCustomerMappingState.SetState(row, ErpCustomerSyncStatus.PendingCreation, null);
        var createRun = new ErpSyncRun
        {
            ConnectionId = c.Id, Operation = "CustomerCreate", Status = "Running",
            StartedUtc = DateTime.UtcNow, CorrelationId = Guid.NewGuid(), CustomerMappingId = row.Id
        };
        _db.Set<ErpSyncRun>().Add(createRun);
        await _state.SaveAsync(row, ct, createRun);
        try
        {
            var result = await provider.CreateCustomerAsync(c, createRequest, ct);

            if (result.Status != ErpCustomerWriteStatus.Succeeded)
                throw new ErpIntegrationException(result.Status == ErpCustomerWriteStatus.Rejected
                    ? "erp_customer_write_rejected" : "customer_write_outcome_unknown");

            // Read back the returned ID and both identity keys before accepting the relationship.
            var created = await provider.FindCustomerByIdAsync(c, result.ExternalId, ct);
            var (createdMobile, createdNational) = await ErpCustomerMappingState.FindCandidatesAsync(provider, c, identity, ct);
            if (created.Count != 1 || created[0].ExternalId != result.ExternalId || created[0].Code != result.Code ||
                createdMobile.Count != 1 || createdNational.Count != 1 ||
                createdMobile[0].ExternalId != result.ExternalId || createdNational[0].ExternalId != result.ExternalId ||
                createdMobile[0].Code != result.Code || createdNational[0].Code != result.Code)
                throw new ErpIntegrationException("customer_write_outcome_unknown");

            await _state.RequireUnchangedIdentityAsync(identity, ct);
            await _state.BindAsync(row, result.ExternalId, result.Code, ct);
            row.ApprovedAmbiguity = false;
            createRun.Status = "Succeeded";
            createRun.Rows = 1;
            createRun.FinishedUtc = DateTime.UtcNow;
            await _state.SaveAsync(row, ct, createRun);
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
                    ErpCustomerMappingState.SetState(persisted, ErpCustomerSyncStatus.RequiresReview, code);
                    await _state.SaveAsync(persisted, cleanup.Token, persistedRun);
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

    private async Task RecordReadFailureAsync(ErpCustomerMapping row, string code, CancellationToken ct)
    {
        var review = row.Status is ErpCustomerSyncStatus.RequiresReview or ErpCustomerSyncStatus.PendingCreation;
        ErpCustomerMappingState.SetState(row, review ? ErpCustomerSyncStatus.RequiresReview : ErpCustomerSyncStatus.Failed,
            review ? row.LastErrorCode ?? "customer_write_outcome_unknown" : code);
        await _state.SaveAsync(row, ct);
    }
}
