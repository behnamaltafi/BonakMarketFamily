using System;
using BonakMarket.Search.Elasticsearch.Domain;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

internal sealed record BuildClaim(SearchIndexBuild Build, Guid Owner)
{
    internal ProductIndexGeneration Generation => ProductIndexGeneration.FromId(Build.IndexNamespace, Build.GenerationId);
}
