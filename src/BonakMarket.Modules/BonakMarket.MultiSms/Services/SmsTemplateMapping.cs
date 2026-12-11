using System.Threading;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using BonakMarket.Core.Data;
using BonakMarket.MultiSms.Domain;

namespace BonakMarket.MultiSms.Services;

public sealed record SmsTemplateMapping(string ExternalTemplateId, IReadOnlyDictionary<string, string> Parameters);
