using BonakMarket.MultiSms.Configuration;

namespace BonakMarket.MultiSms.Services;

public sealed record SmsReadinessResult(bool IsReady, string[] ReadyProviders, SmsReadinessIssue[] Issues);
