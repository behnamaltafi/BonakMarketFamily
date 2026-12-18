using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Catalog.Search;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Stores;
using BonakMarket.Data.Caching;
using BonakMarket.Scheduling;
using BonakMarket.Search.Elasticsearch.Configuration;
using BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;
using BonakMarket.Search.Elasticsearch.Diagnostics;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Search.Elasticsearch.Indexing.Mapping;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;
using BonakMarket.Search.Elasticsearch.Models;
using BonakMarket.Search.Elasticsearch.Search;
using BonakMarket.Search.Elasticsearch.Search.Synonyms;
using BonakMarket.Search.Elasticsearch.Search.Storefront;
using BonakMarket.Search.Elasticsearch.Tasks;

namespace BonakMarket.Search.Elasticsearch.Admin;

// A small adapter over the existing provider stores and native scheduler/settings.
internal sealed class SearchAdminService(SmartDbContext db, ISettingFactory settings, ITaskStore tasks,
    SearchBuildStore builds, ElasticsearchConnectivityProbe probe, SynonymStore synonyms, ProductCandidateReader reader,
    SearchAnalytics analytics, IConfiguration configuration, ActiveProductGenerationSelector selector,
    SearchGenerationStore generations, SearchPublicationStore publication)
{
    internal static SearchAdminSettingsModel Map(ElasticsearchSearchSettings value) => new()
    {
        BuildProcessingEnabled = value.BuildProcessingEnabled,
        IncrementalProcessingEnabled = value.IncrementalProcessingEnabled,
        ChangeCaptureEnabled = value.ChangeCaptureEnabled,
        ReconciliationEnabled = value.ReconciliationEnabled,
        ReconciliationIntervalHours = value.ReconciliationIntervalHours,
        ReconciliationMaxEvidenceAgeHours = value.ReconciliationMaxEvidenceAgeHours
    };

    internal async Task<SearchAdminDashboardModel> ReadDashboardAsync(CancellationToken ct)
    {
        var current = await settings.LoadSettingsAsync<ElasticsearchSearchSettings>(0);
        var model = new SearchAdminDashboardModel
        {
            Settings = Map(current),
            ObservedUtc = DateTime.UtcNow,
            CustomerRoutingAllowed = CustomerRoutingReleaseGate.IsAllowed(configuration),
            CustomerRoutingEnabled = current.Enabled,
            AnalyticsEnabled = analytics.Enabled,
            Analytics = analytics.Snapshot()
        };
        var task = await tasks.GetTaskByTypeAsync<SearchIndexBuildTask>();
        model.TaskEnabled = task?.Enabled == true;
        model.NextRunUtc = task?.NextRunUtc;

        SearchIndexBuild build;
        try { build = await builds.ReadAsync(ct); }
        catch (ArgumentException) { return model; }

        model.Configured = true;
        if (build == null)
            return model;

        model.GenerationId = build.GenerationId;
        model.State = build.State;
        model.LanguageCount = SearchBuildStore.ReadLanguageSnapshot(build).Length;
        model.LanguageOffset = build.LanguageOffset;
        model.Cursor = build.LastProductId;
        model.HighWater = build.HighWaterProductId;
        model.AcknowledgedDocuments = build.AcknowledgedDocuments;
        model.PendingProducts = await db.Set<SearchIndexWork>().AsNoTracking().AsNoCaching()
            .LongCountAsync(x => x.IndexNamespace == build.IndexNamespace && x.Revision > x.ProcessedRevision, ct);
        model.Attempt = build.Attempt;
        model.Paused = build.Paused;
        model.LeaseActive = build.LeaseUntilUtc > model.ObservedUtc;
        model.ActiveGenerationId = build.ActiveGenerationId;
        model.PreviousGenerationId = build.PreviousGenerationId;
        model.PublicationPending = build.PublicationOperationId.HasValue;
        model.PublicationOperationId = build.PublicationOperationId;
        model.PublicationTargetGenerationId = build.PublicationTargetGenerationId;
        model.PublicationDispatched = build.PublicationDispatchedOnUtc.HasValue;
        model.SourceVersion = build.SourceVersion;
        model.CanResumeRetained = !model.LeaseActive && !model.PublicationPending && build.Paused &&
            build.State == SearchIndexBuildState.ScanComplete &&
            (build.GenerationId == build.ActiveGenerationId || build.GenerationId == build.PreviousGenerationId);
        model.LastCompletedSweepUtc = await db.Set<SearchIndexGeneration>().AsNoTracking().AsNoCaching()
            .Where(x => x.IndexNamespace == build.IndexNamespace && x.GenerationId == build.GenerationId)
            .Select(x => x.LastSweepCompletedOnUtc).SingleOrDefaultAsync(ct);
        model.SourceCaptureConfigured = CaptureConfiguration.TryGetEpoch(configuration, out var epoch);
        if (model.SourceCaptureConfigured)
        {
            var capture = await db.Set<SearchCaptureCheckpoint>().AsNoTracking().AsNoCaching()
                .SingleOrDefaultAsync(x => x.IndexNamespace == build.IndexNamespace && x.CoverageEpoch == epoch, ct);
            model.SourceCaptureInitialized = capture?.BootstrapComplete == true && capture.FailureCode == null;
            model.SourceProjectionFenced = capture?.ProjectionFenceEstablished == true;
            model.SourceCapturedVersion = capture?.CapturedThroughVersion;
            model.SourceCaptureWindowThroughVersion = capture?.WindowThroughVersion;
            model.SourceCaptureWindowKind = capture?.WindowThroughVersion.HasValue == true
                ? (int?)capture.WindowSourceKind : null;
            model.SourceCaptureWindowCursorVersion = capture?.WindowThroughVersion.HasValue == true
                ? (long?)capture.WindowCursorVersion : null;
            model.SourceCaptureWindowCursorRowId = capture?.WindowThroughVersion.HasValue == true
                ? (int?)capture.WindowCursorRowId : null;
            model.SourceCaptureWindowClosed = capture != null && CaptureWindow.IsClosed(capture);
            model.SourceCaptureFailure = capture?.FailureCode switch
            {
                "source_capability_unavailable" or "source_boundary_invalid" or "bootstrap_source_changed" or
                "bootstrap_cursor_invalid" or "bootstrap_reference_invalid" or "source_window_overflow" or
                "source_window_invalid" => capture.FailureCode,
                null or "" => null,
                _ => "unknown"
            };
        }

        bool canPublish = build.GenerationId != build.PreviousGenerationId &&
            SearchPublicationStore.CanTarget(build, build.GenerationId);
        bool canRollback = build.PreviousGenerationId.HasValue &&
            SearchPublicationStore.CanTarget(build, build.PreviousGenerationId.Value);
        if (canPublish || canRollback)
        {
            model.PublicationEvidenceStatus = "PublicationBlocked";
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budget.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                bool valid = await publication.InspectEvidenceAsync(build, budget.Token);
                budget.Token.ThrowIfCancellationRequested();
                model.PublicationEvidenceStatus = valid ? "PublicationReady" : "PublicationBlocked";
                model.CanPublishGeneration = valid && canPublish;
                model.CanRollbackGeneration = valid && canRollback;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                model.PublicationEvidenceStatus = "PublicationUnknown";
            }
            catch (Exception ex) when (ex is DbException or InvalidOperationException or ArgumentException or TimeoutException)
            {
                ct.ThrowIfCancellationRequested();
                model.PublicationEvidenceStatus = "PublicationUnknown";
            }
        }
        model.CanReplaceGeneration = !model.LeaseActive && SearchBuildStore.CanReplace(build);
        model.CanChangeBuild = !model.LeaseActive && !model.PublicationPending &&
            build.GenerationId != build.ActiveGenerationId && build.GenerationId != build.PreviousGenerationId;
        model.RetainedCursor = build.RetainedCursor;
        model.RetainedAttempt = build.RetainedAttempt;
        model.RetainedNextRetryUtc = build.RetainedNextRetryUtc;
        model.NextRetryUtc = build.NextRetryUtc;
        var sweepGeneration = model.IsRetainedSweep ? build.ActiveGenerationId : build.GenerationId;
        var sweep = await db.Set<SearchIndexGeneration>().AsNoTracking().AsNoCaching()
            .Where(x => x.IndexNamespace == build.IndexNamespace && x.GenerationId == sweepGeneration)
            .Select(x => new { x.SweepStartedOnUtc, x.LastSweepCompletedOnUtc })
            .SingleOrDefaultAsync(ct);
        model.CurrentSweepStartedUtc = model.ReconciliationCursor > 0 ? sweep?.SweepStartedOnUtc : null;
        model.CurrentSweepCompletedUtc = sweep?.LastSweepCompletedOnUtc;
        if (model.HasSweepCohort && SearchReconciliationSchedule.IsValid(current.ReconciliationIntervalHours,
            current.ReconciliationMaxEvidenceAgeHours))
        {
            var status = await generations.ReadSweepStatusAsync(new BuildClaim(build, Guid.Empty, model.IsRetainedSweep),
                current.ReconciliationIntervalHours, current.ReconciliationMaxEvidenceAgeHours, model.ObservedUtc, ct);
            model.CurrentCohortSweepCompleted = status.CompletedUtc.HasValue;
            model.CurrentSweepCompletedUtc = status.CompletedUtc;
            model.SweepEvidenceExpiresUtc = status.EvidenceExpiresUtc;
            model.SweepRenewalWindowTooShort = status.RenewalWindowTooShort;
            model.SweepScheduleAdvanced = status.AdvancedForRenewal;
            if (model.ReconciliationCursor == 0 && model.TaskEnabled && current.IncrementalProcessingEnabled &&
                current.ReconciliationEnabled && !model.PublicationPending && (!build.Paused || model.IsRetainedSweep))
                model.NextReconciliationUtc = status.NextDueUtc;
        }
        // A key range is cheap to obtain and does not require counting or querying Elasticsearch.
        // Index-only identities and deleted keys make this an estimate, not a product count.
        if (model.ReconciliationCursor > 0)
            model.ReconciliationHighWater = await db.Set<Product>().AsNoTracking().AsNoCaching()
                .ApplyStandardFilter().Where(x => !x.Deleted)
                .Select(x => (int?)x.Id).MaxAsync(ct);
        model.UpdatedUtc = build.UpdatedOnUtc;
        model.FailureCode = build.FailureCode switch
        {
            "attempts_exhausted" or "provisioning_failed" or "index_page_failed" or "index_changes_failed" => build.FailureCode,
            null or "" => null,
            _ => "unknown"
        };
        return model;
    }

    internal async Task SaveSettingsAsync(SearchAdminSettingsModel model)
    {
        if (!SearchReconciliationSchedule.IsValid(model.ReconciliationIntervalHours, model.ReconciliationMaxEvidenceAgeHours))
            throw new ArgumentException("Invalid reconciliation schedule.", nameof(model));

        var current = await settings.LoadSettingsAsync<ElasticsearchSearchSettings>(0);
        var updated = (ElasticsearchSearchSettings)((ISettings)current).Clone();
        // Changing processing settings disarms live routing. Re-enable only
        // through the explicitly confirmed operation with both permissions.
        updated.Enabled = false;
        updated.BuildProcessingEnabled = model.BuildProcessingEnabled;
        updated.IncrementalProcessingEnabled = model.IncrementalProcessingEnabled;
        updated.ChangeCaptureEnabled = model.ChangeCaptureEnabled;
        updated.ReconciliationEnabled = model.ReconciliationEnabled;
        updated.ReconciliationIntervalHours = model.ReconciliationIntervalHours;
        updated.ReconciliationMaxEvidenceAgeHours = model.ReconciliationMaxEvidenceAgeHours;
        await settings.SaveSettingsAsync(updated, 0);
    }

    internal async Task<bool> SetCustomerRoutingAsync(bool enabled, CancellationToken ct)
    {
        if (enabled)
        {
            if (!CustomerRoutingReleaseGate.IsAllowed(configuration) ||
                !await SearchProcessingPolicy.IsEnabledAsync(db, requireLive: false, ct) ||
                (await tasks.GetTaskByTypeAsync<SearchIndexBuildTask>())?.Enabled != true)
                return false;

            using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budget.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                if (await selector.InspectAsync(null, budget.Token) == null)
                    return false;
                budget.Token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return false;
            }
        }

        ct.ThrowIfCancellationRequested();
        var current = await settings.LoadSettingsAsync<ElasticsearchSearchSettings>(0);
        // Recheck the deployment flag and the three processing settings just
        // before persisting. Request-time policy/readiness are independent.
        if (enabled && (!CustomerRoutingReleaseGate.IsAllowed(configuration) ||
            !current.IncrementalProcessingEnabled || !current.ChangeCaptureEnabled || !current.ReconciliationEnabled))
            return false;

        var updated = (ElasticsearchSearchSettings)((ISettings)current).Clone();
        updated.Enabled = enabled;
        await settings.SaveSettingsAsync(updated, 0);
        return true;
    }

    internal Task<ConnectivityState> CheckAsync(CancellationToken ct) => probe.CheckAsync(ct, explicitDiagnostic: true);

    internal async Task<(IReadOnlyList<SelectListItem> Stores, IReadOnlyList<SelectListItem> Languages)> ChoicesAsync(CancellationToken ct)
    {
        var stores = await db.Set<Store>().AsNoTracking().AsNoCaching().OrderBy(x => x.DisplayOrder).ThenBy(x => x.Id)
            .Select(x => new SelectListItem(x.Name, x.Id.ToString())).Take(200).ToListAsync(ct);
        var languages = await db.Set<Language>().AsNoTracking().AsNoCaching().Where(x => x.Published)
            .OrderBy(x => x.DisplayOrder).ThenBy(x => x.Id)
            .Select(x => new SelectListItem(x.Name, x.Id.ToString())).Take(200).ToListAsync(ct);
        return (stores, languages);
    }

    internal async Task RunDiagnosticAsync(SearchDiagnosticModel model, CancellationToken ct)
    {
        using var observation = analytics.TryStart(SearchAnalyticsChannel.Diagnostic);
        try
        {
            await RunDiagnosticCoreAsync(model, observation, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            observation?.Complete(SearchAnalyticsOutcome.Cancelled);
            throw;
        }
        catch (TimeoutException)
        {
            observation?.Complete(SearchAnalyticsOutcome.Timeout);
            throw;
        }
        catch
        {
            observation?.Complete(SearchAnalyticsOutcome.Unavailable);
            throw;
        }
    }

    private async Task RunDiagnosticCoreAsync(SearchDiagnosticModel model, SearchAnalytics.Observation observation,
        CancellationToken ct)
    {
        model.Status = "Unsupported";
        if (!await synonyms.IsScopeValidAsync(model.StoreId, model.LanguageId, ct) ||
            string.IsNullOrWhiteSpace(model.Term) || model.Term.Length > ProductCandidateQuery.MaxTermLength)
        {
            observation?.Complete(SearchAnalyticsOutcome.Unsupported);
            return;
        }

        var build = await builds.ReadAsync(ct);
        if (build == null || build.State != SearchIndexBuildState.ScanComplete ||
            build.SchemaVersion != ProductIndexSchema.Version ||
            !SearchBuildStore.ReadLanguageSnapshot(build).Contains(model.LanguageId))
        {
            model.Status = "Unavailable";
            observation?.Complete(SearchAnalyticsOutcome.NotReady);
            return;
        }

        var policy = await settings.LoadSettingsAsync<SearchSettings>(model.StoreId);
        var fields = policy.GetSearchFields(false);
        var result = await reader.ReadAsync(ProductIndexGeneration.FromId(build.IndexNamespace, build.GenerationId),
            new ProductCandidateRequest(model.Term, model.LanguageId, policy.SearchMode,
                fields.Contains(CatalogSearchQuery.KnownFilters.Sku),
                fields.Contains(CatalogSearchQuery.KnownFilters.ShortDescription), false, false, model.StoreId), ct);
        model.Status = result.Status.ToString();
        model.Total = result.Hits.Count;
        var page = result.Hits.Take(20).ToArray();
        model.ProductIds = page.Select(x => x.ProductId).ToArray();
        model.Scores = page.Select(x => x.Score).ToArray();
        observation?.Complete(result.Status switch
        {
            ProductCandidateStatus.Complete => result.Hits.Count == 0 ?
                SearchAnalyticsOutcome.EmptyCandidates : SearchAnalyticsOutcome.Candidates,
            ProductCandidateStatus.Overflow => SearchAnalyticsOutcome.Overflow,
            ProductCandidateStatus.Unsupported => SearchAnalyticsOutcome.Unsupported,
            _ => SearchAnalyticsOutcome.Unavailable
        });
    }
}
