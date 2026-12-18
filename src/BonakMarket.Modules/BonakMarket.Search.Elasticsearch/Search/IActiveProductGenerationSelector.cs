#nullable enable

using System.Threading;
using System.Threading.Tasks;

namespace BonakMarket.Search.Elasticsearch.Search;

// ScanComplete alone, a successful ping or an enabled flag is not readiness.
// Return null on schema/language/freshness/alias/health uncertainty.
internal interface IActiveProductGenerationSelector
{
    Task<ActiveGenerationEvidence?> TrySelectAsync(int languageId, CancellationToken ct);

    Task<bool> IsCurrentAsync(ActiveGenerationEvidence evidence, CancellationToken ct);
}
