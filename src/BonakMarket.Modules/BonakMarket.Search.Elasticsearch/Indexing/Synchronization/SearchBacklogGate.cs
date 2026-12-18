using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Data.Caching;
using BonakMarket.Messaging.Domain;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Search.Elasticsearch.Indexing.Capture;

namespace BonakMarket.Search.Elasticsearch.Indexing.Synchronization;

// The caller supplies its own short SQL snapshot. Local transport and handler
// completion transition these stages atomically. Unresolved terminal messages
// intentionally fail closed; never read payloads or error strings here.
internal static class SearchBacklogGate
{
    internal static async Task<bool> HasUnresolvedAsync(SmartDbContext db, string indexNamespace, CancellationToken ct) =>
        await db.Set<OutboxMessage>().AsNoTracking().AsNoCaching().AnyAsync(x =>
            x.MessageType == SearchProductsChangedMessage.MessageType && x.Status != OutboxStatus.Published, ct) ||
        await db.Set<InboxMessage>().AsNoTracking().AsNoCaching().AnyAsync(x =>
            x.ConsumerName == SearchProductsChangedHandler.ConsumerName && x.Status != InboxStatus.Processed, ct) ||
        await db.Set<SearchIndexWork>().AsNoTracking().AsNoCaching().AnyAsync(x =>
            x.IndexNamespace == indexNamespace && x.Revision > x.ProcessedRevision, ct);
}
