using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Search.Elasticsearch.Configuration;

namespace BonakMarket.Search.Elasticsearch.Search.Storefront;

// Same global native Setting keys as SettingFactory. Read only these four
// booleans with cancellation, no cached fallback or independent settings store.
internal sealed class SearchRoutingPolicyReader(IDbContextFactory<SmartDbContext> contexts, IConfiguration configuration)
{
    internal async Task<bool> IsEnabledAsync(CancellationToken ct)
    {
        if (!CustomerRoutingReleaseGate.IsAllowed(configuration) || System.Transactions.Transaction.Current != null)
            return false;

        await using var db = await contexts.CreateDbContextAsync(ct);
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer")
            return false;

        return await SearchProcessingPolicy.IsEnabledAsync(db, requireLive: true, ct);
    }
}
