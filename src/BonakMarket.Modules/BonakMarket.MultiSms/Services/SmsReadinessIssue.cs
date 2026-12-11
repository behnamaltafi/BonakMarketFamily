using BonakMarket.MultiSms.Configuration;

namespace BonakMarket.MultiSms.Services;

public sealed record SmsReadinessIssue(string Code, string Provider = null);
