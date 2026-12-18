using System;
using System.Data;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Data.Caching;
using Microsoft.Extensions.Configuration;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Data;
using BonakMarket.Core.Localization;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Search.Elasticsearch.Indexing.Mapping;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

// One SQL-owned lease across baseline pages. State changes are conditional updates,
// not cached settings or in-process locks. No external request runs in this store.
internal sealed class SearchBuildStore(SmartDbContext db, IConfiguration configuration, SearchGenerationStore generations)
{
    internal const int LeaseSeconds = 300;
    internal const int MaxAttempts = 5;
    private const int MaxLanguages = 32;
    private string IndexNamespace => configuration["BonakMarket:Search:Elasticsearch:IndexNamespace"];
    private IQueryable<SearchIndexBuild> Builds => db.Set<SearchIndexBuild>().Where(x => x.IndexNamespace == IndexNamespace);

    internal Task<SearchIndexBuild> ReadAsync(CancellationToken ct)
    {
        ProductIndexGeneration.ValidateNamespace(IndexNamespace);
        return Builds.AsNoTracking().AsNoCaching().SingleOrDefaultAsync(ct);
    }

    // Replacement is explicit and bound to the generation observed by the operator.
    // A failed/abandoned candidate can be replaced, but never a third live candidate.
    internal static bool CanReplace(SearchIndexBuild build)
    {
        if (build == null || build.PublicationOperationId.HasValue ||
            (build.PreviousGenerationId.HasValue &&
                (!build.ActiveGenerationId.HasValue || build.ActiveGenerationId == build.PreviousGenerationId)))
            return false;

        bool retained = build.GenerationId == build.ActiveGenerationId ||
            build.GenerationId == build.PreviousGenerationId;
        return retained ? build.State == SearchIndexBuildState.ScanComplete :
            build.State is SearchIndexBuildState.Cancelled or SearchIndexBuildState.ProvisioningFailed;
    }

    internal async Task<BuildClaim> ReserveAsync(CancellationToken ct, Guid? expectedGenerationId = null)
    {
        EnsureClean();
        var generation = ProductIndexGeneration.New(IndexNamespace);
        var owner = Guid.NewGuid();

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var current = await Builds.AsNoTracking().AsNoCaching().SingleOrDefaultAsync(ct);
        if (expectedGenerationId.HasValue)
        {
            if (expectedGenerationId == Guid.Empty || current?.GenerationId != expectedGenerationId || !CanReplace(current))
                throw new InvalidOperationException("The requested generation is not eligible for replacement.");
        }
        else if (current != null)
        {
            throw new InvalidOperationException("An index generation already exists. Explicit replacement is required.");
        }

        var languages = await db.Set<Language>().AsNoTracking().AsNoCaching().Where(x => x.Published)
            .OrderBy(x => x.Id).Select(x => x.Id).Take(MaxLanguages + 1).ToArrayAsync(ct);
        if (languages.Length == 0 || languages.Length > MaxLanguages)
            throw new InvalidOperationException("The published language set is outside the index build limits.");

        string languageSnapshot = JsonSerializer.Serialize(languages);
        if (current?.ActiveGenerationId != null)
        {
            // A replacement cannot change the mapping or language contract of
            // retained generations until a compatible projection policy exists.
            if (current.SchemaVersion != ProductIndexSchema.Version ||
                !string.Equals(current.LanguageIdsJson, languageSnapshot, StringComparison.Ordinal))
                throw new InvalidOperationException("The retained generation contract changed.");

            var retainedIds = new Guid?[] { current.ActiveGenerationId, current.PreviousGenerationId }
                .Where(x => x.HasValue).Select(x => x.Value).ToArray();
            var retained = await db.Set<SearchIndexGeneration>().AsNoTracking().AsNoCaching()
                .Where(x => x.IndexNamespace == IndexNamespace && retainedIds.Contains(x.GenerationId))
                .ToArrayAsync(ct);
            if (retained.Length != retainedIds.Length || retained.Any(x => !x.BaselineComplete ||
                x.SchemaVersion != ProductIndexSchema.Version ||
                !string.Equals(x.LanguageIdsJson, languageSnapshot, StringComparison.Ordinal) ||
                x.LastAcknowledgedBatchVersion > current.SourceVersion))
                throw new InvalidOperationException("The retained generation metadata is incompatible.");
        }

        var highWater = await db.Set<Product>().AsNoTracking().AsNoCaching().MaxAsync(x => (int?)x.Id, ct) ?? 0;
        var build = new SearchIndexBuild
        {
            IndexNamespace = generation.IndexNamespace, GenerationId = generation.Id,
            SchemaVersion = ProductIndexSchema.Version, State = SearchIndexBuildState.Provisioning,
            LanguageIdsJson = languageSnapshot, HighWaterProductId = highWater,
            LeaseOwner = owner, CreatedOnUtc = DateTime.UtcNow, UpdatedOnUtc = DateTime.UtcNow
        };
        if (current == null)
        {
            db.Set<SearchIndexBuild>().Add(build);
        }
        else
        {
            // One coordinator row survives every rebuild. The old concrete
            // index and its registry entry remain untouched; versions never reset.
            int replaced = await Builds.Where(x => x.GenerationId == current.GenerationId &&
                    x.SourceVersion == current.SourceVersion && x.PublicationOperationId == null &&
                    (x.LeaseUntilUtc == null || x.LeaseUntilUtc <= DateTime.UtcNow))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.GenerationId, generation.Id)
                    .SetProperty(x => x.SchemaVersion, ProductIndexSchema.Version)
                    .SetProperty(x => x.State, SearchIndexBuildState.Provisioning)
                    .SetProperty(x => x.LanguageIdsJson, languageSnapshot)
                    .SetProperty(x => x.HighWaterProductId, highWater)
                    .SetProperty(x => x.LanguageOffset, 0)
                    .SetProperty(x => x.LastProductId, 0)
                    .SetProperty(x => x.AcknowledgedDocuments, 0L)
                    .SetProperty(x => x.Attempt, 0)
                    .SetProperty(x => x.NextRetryUtc, (DateTime?)null)
                    .SetProperty(x => x.Paused, false)
                    .SetProperty(x => x.FailureCode, (string)null)
                    .SetProperty(x => x.RetainedCursor, 0)
                    .SetProperty(x => x.LeaseOwner, (Guid?)owner)
                    .SetProperty(x => x.LeaseUntilUtc, x => (DateTime?)DateTime.UtcNow.AddSeconds(LeaseSeconds))
                    .SetProperty(x => x.CreatedOnUtc, x => DateTime.UtcNow)
                    .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct);
            if (replaced != 1)
                throw new InvalidOperationException("The generation replacement reservation was lost.");
        }
        generations.StageReservation(build);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        int changed = await Builds.Where(x => x.GenerationId == generation.Id && x.LeaseOwner == owner)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseUntilUtc, x => (DateTime?)DateTime.UtcNow.AddSeconds(LeaseSeconds)), ct);
        if (changed != 1)
            throw new InvalidOperationException("The index provisioning reservation was lost.");

        var reserved = await Builds.AsNoTracking().AsNoCaching().SingleAsync(ct);
        await transaction.CommitAsync(ct);
        return new BuildClaim(reserved, owner);
    }

    internal async Task<bool> FinishProvisioningAsync(BuildClaim claim, bool succeeded, CancellationToken ct)
    {
        EnsureClean();
        int changed = await Owned(claim, SearchIndexBuildState.Provisioning)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.State, succeeded ? SearchIndexBuildState.Scanning : SearchIndexBuildState.ProvisioningFailed)
                .SetProperty(x => x.FailureCode, succeeded ? (string)null : "provisioning_failed")
                .SetProperty(x => x.LeaseOwner, (Guid?)null)
                .SetProperty(x => x.LeaseUntilUtc, (DateTime?)null)
                .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct);
        return changed == 1;
    }

    internal Task<BuildClaim> TryClaimPageAsync(CancellationToken ct) =>
        TryClaimAsync(SearchIndexBuildState.Scanning, false, ct);

    internal async Task<BuildClaim> TryClaimChangesAsync(bool reconcile, CancellationToken ct)
    {
        var claim = await TryClaimAsync(SearchIndexBuildState.ScanComplete, reconcile, ct);
        return claim ?? await TryClaimRetainedAsync(reconcile, ct);
    }

    private async Task<BuildClaim> TryClaimRetainedAsync(bool reconcile, CancellationToken ct)
    {
        EnsureClean();
        var owner = Guid.NewGuid();
        // A fully scanned candidate can also fail/pause during common catch-up.
        // Retained generations must keep receiving changes independently.
        var eligible = Builds.Where(x => (x.State != SearchIndexBuildState.ScanComplete || x.Paused) &&
            x.ActiveGenerationId != null && x.PublicationOperationId == null);
        if (!reconcile)
        {
            eligible = eligible.Where(x => db.Set<SearchIndexWork>().Any(w =>
                w.IndexNamespace == x.IndexNamespace && w.Revision > w.ProcessedRevision));
        }

        // Retained synchronization must not inherit candidate pause or failures.
        // Retry with a capped backoff rather than permanently stopping active updates.
        int changed = await eligible.Where(x => x.SchemaVersion == ProductIndexSchema.Version &&
                x.SourceVersion < long.MaxValue &&
                (x.LeaseUntilUtc == null || x.LeaseUntilUtc <= DateTime.UtcNow) &&
                (x.RetainedNextRetryUtc == null || x.RetainedNextRetryUtc <= DateTime.UtcNow))
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.LeaseOwner, (Guid?)owner)
                .SetProperty(x => x.LeaseUntilUtc, x => (DateTime?)DateTime.UtcNow.AddSeconds(LeaseSeconds))
                .SetProperty(x => x.SourceVersion, x => x.SourceVersion + 1)
                .SetProperty(x => x.RetainedAttempt, x => x.RetainedAttempt < MaxAttempts ? x.RetainedAttempt + 1 : MaxAttempts)
                // Retained-only acknowledgements can omit the candidate. Invalidate
                // its partial common sweep; the next common claim starts from zero.
                .SetProperty(x => x.LastProductId, x => x.State == SearchIndexBuildState.ScanComplete ? 0 : x.LastProductId)
                .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct);
        if (changed != 1)
            return null;

        var build = await Builds.AsNoTracking().AsNoCaching().SingleOrDefaultAsync(x => x.LeaseOwner == owner, ct);
        return build == null ? null : new BuildClaim(build, owner, RetainedOnly: true);
    }

    private async Task<BuildClaim> TryClaimAsync(SearchIndexBuildState state, bool reconcile, CancellationToken ct)
    {
        EnsureClean();
        // A crashed final attempt is paused instead of being silently retried forever.
        await Builds.Where(x => x.State == state && x.PublicationOperationId == null && !x.Paused &&
                x.Attempt >= MaxAttempts && (x.LeaseUntilUtc == null || x.LeaseUntilUtc <= DateTime.UtcNow))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Paused, true)
                .SetProperty(x => x.FailureCode, "attempts_exhausted")
                .SetProperty(x => x.LeaseOwner, (Guid?)null)
                .SetProperty(x => x.LeaseUntilUtc, (DateTime?)null)
                .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct);

        var owner = Guid.NewGuid();
        var eligible = Builds.Where(x => x.State == state && x.PublicationOperationId == null);
        if (state == SearchIndexBuildState.ScanComplete && !reconcile)
        {
            eligible = eligible.Where(x => db.Set<SearchIndexWork>().Any(w =>
                w.IndexNamespace == x.IndexNamespace && w.Revision > w.ProcessedRevision));
        }

        int changed = await eligible.Where(x =>
                x.SchemaVersion == ProductIndexSchema.Version && !x.Paused && x.Attempt < MaxAttempts &&
                x.SourceVersion < long.MaxValue &&
                (x.LeaseUntilUtc == null || x.LeaseUntilUtc <= DateTime.UtcNow) &&
                (x.NextRetryUtc == null || x.NextRetryUtc <= DateTime.UtcNow))
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.LeaseOwner, (Guid?)owner)
                .SetProperty(x => x.LeaseUntilUtc, x => (DateTime?)DateTime.UtcNow.AddSeconds(LeaseSeconds))
                .SetProperty(x => x.SourceVersion, x => x.SourceVersion + 1)
                .SetProperty(x => x.Attempt, x => x.Attempt + 1)
                // Switching back to the common cohort invalidates the retained
                // partial cursor. Baseline claims must not change that cursor.
                .SetProperty(x => x.RetainedCursor, x => state == SearchIndexBuildState.ScanComplete ? 0 : x.RetainedCursor)
                .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct);
        if (changed != 1)
            return null;
        var build = await Builds.AsNoTracking().AsNoCaching().SingleOrDefaultAsync(x => x.LeaseOwner == owner, ct);
        return build == null ? null : new BuildClaim(build, owner);
    }

    internal Task<bool> IsOwnedAsync(BuildClaim claim, SearchIndexBuildState state, CancellationToken ct) =>
        Owned(claim, state).AsNoCaching().AnyAsync(ct);

    internal async Task<bool> CompletePageAsync(BuildClaim claim, ProductIndexPageResult page, CancellationToken ct)
    {
        EnsureClean();
        if (page.Failures.Count != 0 || page.LastAcknowledgedProductId < claim.Build.LastProductId ||
            page.LastAcknowledgedProductId > claim.Build.HighWaterProductId ||
            page.AcknowledgedDocuments < 0 || (!page.ScanExhausted && page.LastAcknowledgedProductId == claim.Build.LastProductId))
            throw new ArgumentException("Invalid completed index page.");

        int[] languages = ReadLanguages(claim.Build);
        int nextOffset = claim.Build.LanguageOffset + (page.ScanExhausted ? 1 : 0);
        var nextState = nextOffset == languages.Length ? SearchIndexBuildState.ScanComplete : SearchIndexBuildState.Scanning;
        int nextCursor = page.ScanExhausted ? 0 : page.LastAcknowledgedProductId;
        // The final baseline acknowledgement and metadata are one transaction.
        // Earlier pages retain the existing lightweight conditional update.
        if (nextState != SearchIndexBuildState.ScanComplete)
            return await AdvancePageAsync(claim, page, nextState, nextOffset, nextCursor, ct);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            if (!await IsOwnedAsync(claim, SearchIndexBuildState.Scanning, ct))
                return false;

            await generations.StageBaselineCompleteAsync(claim, ct);
            await db.SaveChangesAsync(ct);
            if (!await AdvancePageAsync(claim, page, nextState, nextOffset, nextCursor, ct))
                return false;

            await transaction.CommitAsync(ct);
            return true;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private async Task<bool> AdvancePageAsync(BuildClaim claim, ProductIndexPageResult page,
        SearchIndexBuildState nextState, int nextOffset, int nextCursor, CancellationToken ct)
    {
        int changed = await Owned(claim, SearchIndexBuildState.Scanning)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.State, nextState)
                .SetProperty(x => x.LanguageOffset, nextOffset)
                .SetProperty(x => x.LastProductId, nextCursor)
                .SetProperty(x => x.AcknowledgedDocuments, x => x.AcknowledgedDocuments + page.AcknowledgedDocuments)
                .SetProperty(x => x.Attempt, 0)
                .SetProperty(x => x.NextRetryUtc, (DateTime?)null)
                .SetProperty(x => x.FailureCode, (string)null)
                .SetProperty(x => x.LeaseOwner, (Guid?)null)
                .SetProperty(x => x.LeaseUntilUtc, (DateTime?)null)
                .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct);
        return changed == 1;
    }

    // Source lag is a normal scheduling deferral. Keep the consumed external
    // version (a language may already have written) but refund the retry count.
    // Never acknowledge work or advance a cursor in this path.
    internal async Task<bool> DeferProjectionAsync(BuildClaim claim, CancellationToken ct)
    {
        EnsureClean();
        var owned = Owned(claim, claim.Build.State);
        int changed = claim.RetainedOnly
            ? await owned.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.RetainedAttempt, x => x.RetainedAttempt > 0 ? x.RetainedAttempt - 1 : 0)
                .SetProperty(x => x.LeaseOwner, (Guid?)null)
                .SetProperty(x => x.LeaseUntilUtc, (DateTime?)null)
                .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct)
            : await owned.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Attempt, x => x.Attempt > 0 ? x.Attempt - 1 : 0)
                .SetProperty(x => x.LeaseOwner, (Guid?)null)
                .SetProperty(x => x.LeaseUntilUtc, (DateTime?)null)
                .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct);
        return changed == 1;
    }

    internal Task<bool> FailPageAsync(BuildClaim claim, CancellationToken ct) =>
        FailAsync(claim, SearchIndexBuildState.Scanning, "index_page_failed", ct);

    internal Task<bool> FailChangesAsync(BuildClaim claim, CancellationToken ct) =>
        claim.RetainedOnly ? FailRetainedAsync(claim, ct) :
            FailAsync(claim, SearchIndexBuildState.ScanComplete, "index_changes_failed", ct);

    private async Task<bool> FailRetainedAsync(BuildClaim claim, CancellationToken ct)
    {
        EnsureClean();
        int delay = Math.Min(300, 15 * (1 << Math.Clamp(claim.Build.RetainedAttempt - 1, 0, 4)));
        int changed = await Owned(claim, claim.Build.State)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.RetainedNextRetryUtc, x => (DateTime?)DateTime.UtcNow.AddSeconds(delay))
                .SetProperty(x => x.LeaseOwner, (Guid?)null)
                .SetProperty(x => x.LeaseUntilUtc, (DateTime?)null)
                .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct);
        return changed == 1;
    }

    private async Task<bool> FailAsync(BuildClaim claim, SearchIndexBuildState state, string failureCode, CancellationToken ct)
    {
        EnsureClean();
        var pause = claim.Build.Attempt >= MaxAttempts;
        int delay = Math.Min(300, 15 * (1 << Math.Min(claim.Build.Attempt - 1, 4)));
        int changed = await Owned(claim, state)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Paused, pause)
                .SetProperty(x => x.FailureCode, failureCode)
                .SetProperty(x => x.NextRetryUtc, x => (DateTime?)DateTime.UtcNow.AddSeconds(delay))
                .SetProperty(x => x.LeaseOwner, (Guid?)null)
                .SetProperty(x => x.LeaseUntilUtc, (DateTime?)null)
                .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct);
        return changed == 1;
    }

    internal async Task<bool> SetPausedAsync(Guid generationId, bool paused, CancellationToken ct)
    {
        EnsureClean();
        // Pause/resume only at a safe boundary, never revoke an in-flight lease.
        int changed = await Builds.Where(x => x.GenerationId == generationId && x.PublicationOperationId == null &&
                (!paused || (x.ActiveGenerationId != generationId && x.PreviousGenerationId != generationId)) &&
                (x.State == SearchIndexBuildState.Scanning || x.State == SearchIndexBuildState.ScanComplete) &&
                (x.LeaseUntilUtc == null || x.LeaseUntilUtc <= DateTime.UtcNow))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Paused, paused)
                .SetProperty(x => x.Attempt, x => paused ? x.Attempt : 0)
                .SetProperty(x => x.NextRetryUtc, (DateTime?)null)
                .SetProperty(x => x.LeaseOwner, (Guid?)null)
                .SetProperty(x => x.LeaseUntilUtc, (DateTime?)null)
                .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct);
        return changed == 1;
    }

    internal async Task<bool> CancelAsync(Guid generationId, CancellationToken ct)
    {
        EnsureClean();
        // Cancel does not delete the index or reset the version counter.
        int changed = await Builds.Where(x => x.GenerationId == generationId && x.PublicationOperationId == null &&
                x.ActiveGenerationId != generationId && x.PreviousGenerationId != generationId &&
                (x.State == SearchIndexBuildState.Scanning || x.State == SearchIndexBuildState.Provisioning ||
                 x.State == SearchIndexBuildState.ProvisioningFailed || x.State == SearchIndexBuildState.ScanComplete) &&
                (x.LeaseUntilUtc == null || x.LeaseUntilUtc <= DateTime.UtcNow))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, SearchIndexBuildState.Cancelled)
                .SetProperty(x => x.Paused, true)
                .SetProperty(x => x.LeaseOwner, (Guid?)null)
                .SetProperty(x => x.LeaseUntilUtc, (DateTime?)null)
                .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct);
        return changed == 1;
    }

    internal static int[] ReadLanguages(SearchIndexBuild build)
    {
        var languages = ReadLanguageSnapshot(build);
        if (build.LanguageOffset < 0 || build.LanguageOffset >= languages.Length)
            throw new InvalidOperationException("The stored index language cursor is invalid.");
        return languages;
    }

    internal static int[] ReadLanguageSnapshot(SearchIndexBuild build)
    {
        var languages = JsonSerializer.Deserialize<int[]>(build.LanguageIdsJson);
        if (languages == null || languages.Length == 0 || languages.Length > MaxLanguages ||
            languages.Any(x => x <= 0) || languages.Distinct().Count() != languages.Length)
            throw new InvalidOperationException("The stored index language set is invalid.");
        return languages;
    }

    internal IQueryable<SearchIndexBuild> Owned(BuildClaim claim, SearchIndexBuildState state) =>
        Builds.Where(x => x.GenerationId == claim.Build.GenerationId && x.SchemaVersion == ProductIndexSchema.Version &&
            x.State == state && x.PublicationOperationId == null && x.LeaseOwner == claim.Owner && x.LeaseUntilUtc > DateTime.UtcNow &&
            x.SourceVersion == claim.Build.SourceVersion && x.ActiveGenerationId == claim.Build.ActiveGenerationId &&
            x.PreviousGenerationId == claim.Build.PreviousGenerationId);

    internal void EnsureClean()
    {
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" ||
            db.Database.CurrentTransaction != null || System.Transactions.Transaction.Current != null ||
            db.ChangeTracker.Entries().Any())
            throw new InvalidOperationException("Index coordination requires a fresh SQL Server context.");
        ProductIndexGeneration.ValidateNamespace(IndexNamespace);
    }
}
