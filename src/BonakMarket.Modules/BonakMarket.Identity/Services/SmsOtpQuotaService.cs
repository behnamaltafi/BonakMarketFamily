using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Messaging;
using BonakMarket.Identity.Configuration;
using BonakMarket.Identity.Domain;

namespace BonakMarket.Identity.Services;

/// <summary>Owns persistent per-phone and per-account OTP send quotas.</summary>
public sealed class SmsOtpQuotaService(SmartDbContext _db, ISettingFactory _settings)
{
    internal async Task<int> GetLoginRetryAfterAsync(string phone, CancellationToken ct = default)
    {
        var canonical = SmsPhoneNormalizer.Normalize(phone);
        if (canonical is null) return 0;
        var policy = await _settings.LoadSettingsAsync<CustomerIdentitySettings>();
        var key = "login-phone:" + canonical;
        var row = await _db.Set<SmsOtpQuota>().AsNoTracking().FirstOrDefaultAsync(x => x.QuotaKey == key, ct);
        if (row is null) return 0;
        var now = DateTime.UtcNow;
        var cooldown = row.LastSendUtc.AddSeconds(policy.EffectiveOtpResendIntervalSeconds());
        var reset = row.WindowStartUtc.AddDays(1);
        var until = row.SentCount >= policy.EffectiveOtpMaxDailyRequests() && reset > now
            ? (reset > cooldown ? reset : cooldown) : cooldown;
        return until > now ? OtpFlowException.SecondsUntil(until, now) : 0;
    }

    internal async Task<bool> ConsumeEnrollmentQuotaAsync(int customerId, CancellationToken ct)
        => await ConsumeQuotaAsync("enroll-account:" + customerId,
            TimeSpan.FromSeconds((await _settings.LoadSettingsAsync<CustomerIdentitySettings>()).EffectiveOtpResendIntervalSeconds()), ct);

    internal async Task<bool> ConsumeQuotaAsync(string key, TimeSpan cooldown, CancellationToken ct, bool reportLimits = false)
    {
        var policy = await _settings.LoadSettingsAsync<CustomerIdentitySettings>();
        var now = DateTime.UtcNow;
        var quotas = _db.Set<SmsOtpQuota>();
        var row = await quotas.FirstOrDefaultAsync(x => x.QuotaKey == key, ct);

        if (row is not null)
        {
            if (row.LastSendUtc > now.Subtract(cooldown))
            {
                if (reportLimits) throw new OtpFlowException("otp_resend_too_soon",
                    OtpFlowException.SecondsUntil(row.LastSendUtc.Add(cooldown), now));
                return false;
            }

            if (row.WindowStartUtc <= now.AddDays(-1))
            {
                row.WindowStartUtc = now;
                row.SentCount = 0;
            }

            if (row.SentCount >= policy.EffectiveOtpMaxDailyRequests())
            {
                if (reportLimits) throw new OtpFlowException("otp_daily_limit",
                    OtpFlowException.SecondsUntil(row.WindowStartUtc.AddDays(1), now));
                return false;
            }
        }

        var quota = row ?? new SmsOtpQuota
        {
            QuotaKey = key,
            WindowStartUtc = now
        };

        quota.LastSendUtc = now;
        quota.SentCount++;
        quota.Version++;

        if (row is null)
        {
            quotas.Add(quota);
        }

        try
        {
            await _db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            _db.ChangeTracker.Clear();
            return false;
        }
    }
}
