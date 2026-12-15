using System.Threading;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using BonakMarket.Core.Data;
using BonakMarket.MultiSms.Domain;

namespace BonakMarket.MultiSms.Services;

public sealed record SmsTemplateDefinition(string Key, bool IsOtp, bool IsActive, string[] Parameters,
    IReadOnlyDictionary<string, SmsTemplateMapping> Providers, string Title = null, int Id = 0);
