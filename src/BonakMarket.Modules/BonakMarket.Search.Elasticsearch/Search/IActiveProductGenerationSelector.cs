using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

namespace BonakMarket.Search.Elasticsearch.Search;

// Implemented by the future alias/readiness lifecycle (phases 11 and 12).
// ScanComplete alone, a successful ping or an enabled flag is not readiness.
// Return null on schema/language/freshness/alias/health uncertainty.
internal interface IActiveProductGenerationSelector
{
    Task<ProductIndexGeneration> TrySelectAsync(int languageId, CancellationToken ct);
}
