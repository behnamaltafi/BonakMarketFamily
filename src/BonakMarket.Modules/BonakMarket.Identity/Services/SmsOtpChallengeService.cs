using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Messaging;
using BonakMarket.Identity.Configuration;
using BonakMarket.Identity.Domain;

namespace BonakMarket.Identity.Services;

/// <summary>Manages protected OTP challenges and reauthentication proofs without changing account bindings.</summary>
public sealed class SmsOtpChallengeService(SmartDbContext _db, ISmsSender _sms, ISettingFactory _settings,
    ISmsDeliveryAvailability _delivery, IDataProtectionProvider protection)
{
    private readonly IDataProtector _codeProtector = protection.CreateProtector("BonakMarket.MultiSms.Otp.v1");

    internal async Task<bool> IsEnabledForPurposeAsync(string purpose, CancellationToken ct = default)
    {
        var settings = await _settings.LoadSettingsAsync<CustomerIdentitySettings>();
        return settings.OtpLoginEnabled &&
            await _delivery.IsOtpTemplateAvailableAsync(settings.GetOtpTemplateKey(purpose), ct);
    }

    internal async Task<string> CreateReauthProofAsync(Customer customer, string phone, SmsOtpChallenge challenge, CancellationToken ct)
    {
        var proof = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var now = DateTime.UtcNow;
        await using var transaction = await _db.Database.BeginTransactionAsync(ct);
        try
        {
            var deleted = await _db.Set<SmsOtpChallenge>().Where(x => x.Id == challenge.Id && x.Version == challenge.Version &&
                x.ExpiresOnUtc > now).ExecuteDeleteAsync(ct);
            if (deleted != 1) return null;
            _db.Entry(challenge).State = EntityState.Detached;
            await _db.Set<SmsOtpChallenge>().Where(x => x.Purpose == "reauth-proof:" + customer.Id).ExecuteDeleteAsync(ct);
            _db.Set<SmsOtpChallenge>().Add(new SmsOtpChallenge
            {
                Phone = phone, Purpose = "reauth-proof:" + customer.Id,
                ProtectedCode = _codeProtector.Protect(proof), ExpiresOnUtc = now.AddMinutes(10),
                LastSentOnUtc = now, WindowStartUtc = now, Version = 1
            });
            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return proof;
        }
        catch (DbUpdateException) { await transaction.RollbackAsync(ct); _db.ChangeTracker.Clear(); return null; }
    }

    internal async Task<SmsOtpChallenge> GetReauthProofAsync(int id, string phone, string proof, CancellationToken ct)
    {
        if (proof is not { Length: 64 }) return null;
        var row = await _db.Set<SmsOtpChallenge>().AsNoTracking().FirstOrDefaultAsync(x =>
            x.Phone == phone && x.Purpose == "reauth-proof:" + id && x.ExpiresOnUtc > DateTime.UtcNow, ct);
        if (row == null) return null;
        try
        {
            return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(_codeProtector.Unprotect(row.ProtectedCode)),
                Encoding.UTF8.GetBytes(proof)) ? row : null;
        }
        catch (CryptographicException) { return null; }
    }

    internal async Task<bool> IssueCodeAsync(string phone, string purpose, CancellationToken ct)
    {
        var settings = await _settings.LoadSettingsAsync<CustomerIdentitySettings>();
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
        catch (DbUpdateException)
        {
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
        var policy = await _settings.LoadSettingsAsync<CustomerIdentitySettings>();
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
            catch (DbUpdateException)
            {
                _db.ChangeTracker.Clear();
            }
            return null;
        }

        return record;
    }
}
