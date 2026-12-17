using System;
using System.Linq;
using BonakMarket.Search.Elasticsearch.Domain;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

internal sealed record BuildClaim(SearchIndexBuild Build, Guid Owner)
{
    internal ProductIndexGeneration Generation => ProductIndexGeneration.FromId(Build.IndexNamespace, Build.GenerationId);

    // The role pointers are captured by the same SQL claim as the source version.
    // A rollback may leave the current coordinator pointing at the previous generation.
    internal ProductIndexGeneration[] SynchronizationTargets()
    {
        if (Build.PreviousGenerationId.HasValue &&
            (!Build.ActiveGenerationId.HasValue || Build.ActiveGenerationId == Build.PreviousGenerationId))
            throw new InvalidOperationException("The retained generation roles are invalid.");

        return new Guid?[] { Build.ActiveGenerationId, Build.PreviousGenerationId, Build.GenerationId }
            .Where(x => x.HasValue).Select(x => x.Value).Distinct()
            .Select(x => ProductIndexGeneration.FromId(Build.IndexNamespace, x)).ToArray();
    }
}
