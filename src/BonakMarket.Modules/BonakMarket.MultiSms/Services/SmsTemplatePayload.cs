using System.Threading;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using BonakMarket.Core.Data;
using BonakMarket.MultiSms.Domain;

namespace BonakMarket.MultiSms.Services;

public sealed record SmsTemplatePayload(string ExternalTemplateId, IReadOnlyDictionary<string, string> Parameters);
