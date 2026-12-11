using System.Threading;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using BonakMarket.Core.Data;
using BonakMarket.MultiSms.Domain;

namespace BonakMarket.MultiSms.Services;

public sealed class SmsTemplateCatalog(SmartDbContext db) : ISmsTemplateCatalog
{
    public async Task<SmsTemplateDefinition> FindAsync(string key, CancellationToken ct)
    {
        if (!SmsTemplateRules.IsName(key, 80)) return null;
        key = key.ToUpperInvariant();
        var template = await db.Set<SmsTemplate>().AsNoTracking().SingleOrDefaultAsync(x => x.Key == key, ct);
        if (template is null) return null;
        var rows = await db.Set<SmsTemplateProvider>().AsNoTracking().Where(x => x.TemplateId == template.Id).ToListAsync(ct);
        return ToDefinition(template, rows);
    }

    public async Task<IReadOnlyList<SmsTemplateDefinition>> ListActiveOtpAsync(CancellationToken ct)
        => (await ListAsync(ct)).Where(x => x.IsOtp && x.IsActive).ToArray();

    public async Task<IReadOnlyList<SmsTemplateDefinition>> ListAsync(CancellationToken ct)
    {
        var definitions = await db.Set<SmsTemplate>().AsNoTracking()
            .OrderBy(x => x.Key).ToListAsync(ct);
        if (definitions.Count == 0) return Array.Empty<SmsTemplateDefinition>();

        // A bounded number of database queries regardless of the number of templates.
        var rows = await db.Set<SmsTemplateProvider>().AsNoTracking()
            .ToListAsync(ct);
        var byTemplate = rows.ToLookup(x => x.TemplateId);
        return definitions.Select(t => ToDefinition(t, byTemplate[t.Id])).ToArray();
    }

    private static SmsTemplateDefinition ToDefinition(SmsTemplate template, IEnumerable<SmsTemplateProvider> rows)
    {
        return new SmsTemplateDefinition(template.Key, template.IsOtp, template.IsActive,
            JsonSerializer.Deserialize<string[]>(template.Parameters),
            rows.ToDictionary(x => x.ProviderName, x => new SmsTemplateMapping(x.ExternalTemplateId,
                JsonSerializer.Deserialize<Dictionary<string, string>>(x.ParameterMapping)), StringComparer.OrdinalIgnoreCase),
            template.Title, template.Id);
    }
}
