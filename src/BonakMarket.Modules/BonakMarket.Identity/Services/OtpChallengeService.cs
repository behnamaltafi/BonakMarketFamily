using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Identity;
using BonakMarket.Events;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Messaging;
using BonakMarket.Identity.Configuration;
using BonakMarket.Identity.Domain;
using BonakMarket.Identity.Security;

namespace BonakMarket.Identity.Services;

/// <summary>Owns protected OTP challenges, persistent quotas, delivery eligibility and verification.</summary>
public sealed class OtpChallengeService(SmartDbContext _db, ISmsSender _sms, ISettingFactory _settings,
    ISmsDeliveryAvailability _delivery, IDataProtectionProvider protection)
{
    /// <summary>Gets or sets the native contextual logger.</summary>
    public ILogger Logger { get; set; } = NullLogger.Instance;

    internal const string ProtectionPurpose = "BonakMarket.MultiSms.Otp.v1";
    private readonly IDataProtector _codeProtector = protection.CreateProtector(ProtectionPurpose);

    internal async Task<bool> IsEnabledForPurposeAsync(string purpose, CancellationToken ct = default)
    {
        var settings = await GetOtpSettingsAsync();
        return settings.OtpLoginEnabled &&
            await _delivery.IsOtpTemplateAvailableAsync(settings.GetOtpTemplateKey(purpose), ct);
    }

    internal Task<CustomerIdentitySettings> GetOtpSettingsAsync()
        => _settings.LoadSettingsAsync<CustomerIdentitySettings>();

    internal async Task<int> GetLoginRetryAfterAsync(string phone, CancellationToken ct = default)
    {
        var canonical = SmsPhoneNormalizer.Normalize(phone);
        if (canonical is null) return 0;
        var policy = await GetOtpSettingsAsync();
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
            TimeSpan.FromSeconds((await GetOtpSettingsAsync()).EffectiveOtpResendIntervalSeconds()), ct);

    internal async Task<bool> ConsumeQuotaAsync(string key, TimeSpan cooldown, CancellationToken ct, bool reportLimits = false)
    {
        var policy = await GetOtpSettingsAsync();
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
        catch (DbUpdateException ex)
        {
            OtpPersistenceDiagnostics.LogUnexpectedFailure(_db, Logger, ex, "quota");
            _db.ChangeTracker.Clear();
            return false;
        }
    }

    internal async Task<bool> IssueCodeAsync(string phone, string purpose, CancellationToken ct)
    {
        var settings = await GetOtpSettingsAsync();
        var templateKey = settings.GetOtpTemplateKey(purpose);
        if (!settings.OtpLoginEnabled || !await _delivery.IsOtpTemplateAvailableAsync(templateKey, ct))
            return false;

        var now = DateTime.UtcNow;
        var challenges = _db.Set<SmsOtpChallenge>();
        var current = await challenges.FirstOrDefaultAsync(
            x => x.Phone == phone && x.Purpose == purpose, ct);

        if (current is not null)
        {
            // Login has an independent quota covering consumed challenges.
            if (purpose != "login" && current.LastSentOnUtc > now.AddSeconds(-settings.EffectiveOtpResendIntervalSeconds()))
            {
                return false;
            }

            if (current.WindowStartUtc <= now.AddDays(-1))
            {
                current.WindowStartUtc = now;
                current.SentInWindow = 0;
            }

            if (purpose != "login" && current.SentInWindow >= settings.EffectiveOtpMaxDailyRequests())
            {
                return false;
            }
        }

        string code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var record = current ?? new SmsOtpChallenge
        {
            Phone = phone,
            Purpose = purpose,
            WindowStartUtc = now
        };

        record.ProtectedCode = _codeProtector.Protect(code);
        record.ExpiresOnUtc = now.AddSeconds(settings.EffectiveOtpExpirationSeconds());
        record.LastSentOnUtc = now;
        record.FailedAttempts = 0;
        record.SentInWindow++;
        record.Version++;

        if (current is null)
        {
            challenges.Add(record);
        }

        // The concurrency token and unique (phone,purpose) index stop parallel
        // requests from issuing several valid codes for the same destination.
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            OtpPersistenceDiagnostics.LogUnexpectedFailure(_db, Logger, ex, "issue");
            _db.ChangeTracker.Clear();
            return false;
        }

        try
        {
            await _sms.SendAsync(new SmsSendRequest(phone, null, SmsMessageKind.Otp)
            {
                DeliveryMode = SmsDeliveryMode.Template,
                TemplateKey = templateKey,
                VerificationCode = code
            }, ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never automatically retry an unknown provider outcome: duplicate
            // authentication SMS may be sent. A failed send retains its cooldown.
            return false;
        }
    }

    internal async Task<SmsOtpChallenge> ValidateCodeAsync(
        string phone, string purpose, string code, CancellationToken ct, long? sentTicks = null)
    {
        if (code is not { Length: 6 } || !code.All(char.IsAsciiDigit))
        {
            return null;
        }

        var record = await _db.Set<SmsOtpChallenge>().FirstOrDefaultAsync(
            x => x.Phone == phone && x.Purpose == purpose, ct);
        var policy = await GetOtpSettingsAsync();
        if (record is null || string.IsNullOrWhiteSpace(record.ProtectedCode) ||
            (sentTicks.HasValue && record.LastSentOnUtc.Ticks != sentTicks.Value))
            return null;

        if (record.ExpiresOnUtc <= DateTime.UtcNow)
        {
            if (purpose == "login") throw new OtpFlowException("otp_expired");
            return null;
        }

        if (record.FailedAttempts >= policy.EffectiveOtpMaxVerificationAttempts())
        {
            if (purpose == "login") throw new OtpFlowException("otp_attempt_limit");
            return null;
        }

        bool valid = false;
        try
        {
            var expected = _codeProtector.Unprotect(record.ProtectedCode);
            valid = CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(code));
        }
        catch (CryptographicException)
        {
            // A rotated/lost key ring fails closed.
        }

        if (!valid)
        {
            record.FailedAttempts++;
            record.Version++;
            try
            {
                await _db.SaveChangesAsync(ct);
                if (purpose == "login" && record.FailedAttempts >= policy.EffectiveOtpMaxVerificationAttempts())
                    throw new OtpFlowException("otp_attempt_limit");
            }
            catch (DbUpdateException ex)
            {
                OtpPersistenceDiagnostics.LogUnexpectedFailure(_db, Logger, ex, "verify");
                _db.ChangeTracker.Clear();
            }
            return null;
        }

        return record;
    }
}
