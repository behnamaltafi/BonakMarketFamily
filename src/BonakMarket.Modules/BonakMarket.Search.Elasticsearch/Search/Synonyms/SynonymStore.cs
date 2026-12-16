using System;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Logging;
using BonakMarket.Core.Identity;
using System.Text.Json;
using BonakMarket.Core.Seo;
using BonakMarket.Core.Stores;
using BonakMarket.Data.Caching;

namespace BonakMarket.Search.Elasticsearch.Search.Synonyms;

// Provider-owned policy persisted through native Settings, scoped by actual store
// and language. The admin endpoint enforces configuration permission and
// antiforgery before invoking PublishAsync with the authenticated actor.
internal sealed class SynonymStore(SmartDbContext db, ISettingService settings,
    IActivityLogger activity, ILocalizationService localization)
{
    private const string Prefix = "bonakmarket.search.elasticsearch.synonyms.";
    private const string AuditResource = "Plugins.Search.Elasticsearch.Synonyms.Audit";

    internal async Task<SynonymSnapshot> ReadAsync(int storeId, int languageId, CancellationToken ct)
    {
        if (storeId <= 0 || languageId <= 0)
            return null;

        // Read the committed exact setting rather than the native fallback/cache.
        // A malformed or duplicate active value cannot silently change semantics.
        var rows = await ReadValuesAsync(storeId, languageId, ct);
        if (rows.Length > 1)
            return null;
        return SynonymPolicy.TryRead(rows.SingleOrDefault(), storeId, languageId, out var result)
            ? result
            : null;
    }

    internal async Task<SynonymPolicy.Document> ReadEditorAsync(int storeId, int languageId, CancellationToken ct)
    {
        if (!await IsScopeValidAsync(storeId, languageId, ct))
            return null;
        var rows = await ReadValuesAsync(storeId, languageId, ct);
        if (rows.Length > 1 || !SynonymPolicy.TryRead(rows.SingleOrDefault(), storeId, languageId, out _))
            return null;

        return rows.Length == 0
            ? new SynonymPolicy.Document(storeId, languageId, 0, false, Array.Empty<SynonymRule>())
            : JsonSerializer.Deserialize<SynonymPolicy.Document>(rows[0], new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    internal async Task<bool> IsScopeValidAsync(int storeId, int languageId, CancellationToken ct)
    {
        if (storeId <= 0 || languageId <= 0)
            return false;
        var languageName = NamedEntity.GetEntityName<Language>();
        return await db.Set<Store>().AsNoTracking().AsNoCaching().AnyAsync(x => x.Id == storeId, ct) &&
            await db.Set<Language>().AsNoTracking().AsNoCaching().AnyAsync(x => x.Id == languageId && x.Published &&
                (!x.LimitedToStores || db.Set<StoreMapping>().Any(m => m.EntityName == languageName &&
                    m.EntityId == languageId && m.StoreId == storeId)), ct);
    }

    internal async Task<long> PublishAsync(int storeId, int languageId, long expectedRevision,
        bool enabled, SynonymRule[] rules, Customer actor, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (expectedRevision < 0 || expectedRevision == long.MaxValue ||
            db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" ||
            db.Database.CurrentTransaction != null || System.Transactions.Transaction.Current != null ||
            db.ChangeTracker.Entries().Any())
            throw new InvalidOperationException("Synonym publication requires a clean SQL Server scope and revision.");

        var document = new SynonymPolicy.Document(storeId, languageId, expectedRevision + 1, enabled, rules);
        if (!SynonymPolicy.TryValidate(document, storeId, languageId, out _))
            throw new ArgumentException("Invalid synonym policy.");
        var json = SynonymPolicy.Serialize(document);
        if (json.Length > SynonymPolicy.MaxJsonLength ||
            !SynonymPolicy.TryRead(json, storeId, languageId, out _))
            throw new ArgumentException("The synonym policy exceeds its limits.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            if (!await IsScopeValidAsync(storeId, languageId, ct))
                throw new ArgumentException("The synonym store or language is not available.");

            var rows = await ReadValuesAsync(storeId, languageId, ct);
            if (rows.Length > 1 || !SynonymPolicy.TryRead(rows.SingleOrDefault(), storeId, languageId, out var current) ||
                current.Revision != expectedRevision)
                throw new InvalidOperationException("The synonym policy revision has changed or is invalid.");

            // Audit metadata is staged in the same context before saving. The
            // native logger may return null when the type is disabled or no actor
            // is available; in that case deliberately refuse publication.
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
            var comment = localization.GetResource(AuditResource);
            if (string.IsNullOrWhiteSpace(comment) || comment == AuditResource ||
                actor == null || actor.Id <= 0 || actor.IsSystemAccount ||
                activity.LogActivity(KnownActivityLogTypes.EditSettings, comment, actor, storeId,
                    languageId, expectedRevision, document.Revision, hash) == null)
                throw new InvalidOperationException("Synonym publication requires an enabled native activity audit.");

            await settings.ApplySettingAsync(Key(languageId), json, storeId);
            ct.ThrowIfCancellationRequested();
            await db.SaveChangesAsync(ct);
            if (db.ChangeTracker.HasChanges())
                throw new InvalidOperationException("Synonym publication changes were not persisted.");
            await tx.CommitAsync(ct);
            return document.Revision;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private Task<string[]> ReadValuesAsync(int storeId, int languageId, CancellationToken ct)
    {
        var key = Key(languageId);
        // SQL limits materialized value length even if a raw setting was edited.
        // Oversized/null values are invalid, not treated as missing.
        return db.Set<Setting>().AsNoTracking().AsNoCaching()
            .Where(x => x.Name == key && x.StoreId == storeId)
            .Select(x => x.Value == null || x.Value.Length > SynonymPolicy.MaxJsonLength ? "" : x.Value)
            .Take(2).ToArrayAsync(ct);
    }

    private static string Key(int languageId) =>
        Prefix + languageId.ToString(CultureInfo.InvariantCulture);
}
