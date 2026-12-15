using System.Threading;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using BonakMarket.Core.Data;
using BonakMarket.MultiSms.Domain;

namespace BonakMarket.MultiSms.Services;

public interface ISmsTemplateCatalog
{
    Task<SmsTemplateDefinition> FindAsync(string key, CancellationToken ct);
    Task<IReadOnlyList<SmsTemplateDefinition>> ListAsync(CancellationToken ct)
        => Task.FromResult<IReadOnlyList<SmsTemplateDefinition>>(Array.Empty<SmsTemplateDefinition>());
    Task<IReadOnlyList<SmsTemplateDefinition>> ListActiveOtpAsync(CancellationToken ct)
        => Task.FromResult<IReadOnlyList<SmsTemplateDefinition>>(Array.Empty<SmsTemplateDefinition>());
}
