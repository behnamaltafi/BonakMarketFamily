using System;
using System.Linq;
using BonakMarket.Search.Elasticsearch.Indexing.Mapping;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

// Concrete, never reused generation names. The namespace is supplied only by trusted
// deployment configuration and must identify an independently isolated tenant.
internal sealed class ProductIndexGeneration
{
    private ProductIndexGeneration(string indexNamespace, Guid id)
    {
        IndexNamespace = indexNamespace;
        Id = id;
    }

    internal string IndexNamespace { get; }
    internal Guid Id { get; }
    internal string Name => $"bonak-products-{IndexNamespace}-v{ProductIndexSchema.Version}-{Id:N}";

    internal static ProductIndexGeneration New(string indexNamespace) =>
        FromId(indexNamespace, Guid.NewGuid());

    internal static ProductIndexGeneration FromId(string indexNamespace, Guid id)
    {
        ValidateNamespace(indexNamespace);
        if (id == Guid.Empty)
            throw new ArgumentException("Invalid product index generation identity.", nameof(id));
        return new ProductIndexGeneration(indexNamespace, id);
    }

    internal static void ValidateNamespace(string indexNamespace)
    {
        if (string.IsNullOrEmpty(indexNamespace) || indexNamespace.Length > 40 ||
            !indexNamespace.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-') ||
            indexNamespace[0] == '-' || indexNamespace[^1] == '-')
            throw new ArgumentException("Invalid product index namespace.", nameof(indexNamespace));
    }
}
