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

/// <summary>Coordinates authenticated phone enrollment, reauthentication proof and phone changes.</summary>
public sealed class PhoneVerificationService(SmartDbContext _db, IStorefrontSmsProfileService _profile,
    UserManager<Customer> _userManager, OtpChallengeService _challenges, IDataProtectionProvider protection)
{
    /// <summary>Gets or sets the native contextual logger.</summary>
    public ILogger Logger { get; set; } = NullLogger.Instance;

    private readonly IDataProtector _codeProtector = protection.CreateProtector(OtpChallengeService.ProtectionPurpose);

    private Task<string> GetVerifiedPhoneAsync(int customerId, CancellationToken ct)
        => _profile.GetVerifiedPhoneAsync(customerId, ct);

    private async Task<bool> IsVerificationEnabledAsync() => (await _challenges.GetOtpSettingsAsync()).OtpLoginEnabled;

    internal async Task<bool> RequestPhoneChangeAsync(Customer customer, string phone, string proof, CancellationToken ct = default)
    {
        var canonical = SmsPhoneNormalizer.Normalize(phone);
        if (canonical is null || customer is null || !customer.Active || customer.Deleted ||
            !customer.IsRegistered() || !await _challenges.IsEnabledForPurposeAsync("enroll:" + customer.Id, ct))
        {
            return false;
        }

        if (await _db.Set<SmsLoginPhone>().AsNoTracking().AnyAsync(
            x => x.Phone == canonical && x.CustomerId != customer.Id, ct))
        {
            return false;
        }

        var existing = await GetVerifiedPhoneAsync(customer.Id, ct);
        if (existing != null && (existing == canonical || await GetReauthProofAsync(customer.Id, existing, proof, ct) == null))
            return false;
        if (!CustomerGuildPolicy.IsExempt(customer) &&
            await _db.Customers.IgnoreQueryFilters().AnyAsync(x => x.Id != customer.Id && x.Username == SmsPhoneNormalizer.ToProviderPhone(canonical), ct))
            return false;

        if (!await _challenges.ConsumeEnrollmentQuotaAsync(customer.Id, ct))
        {
            return false;
        }

        return await _challenges.IssueCodeAsync(canonical, "enroll:" + customer.Id, ct);
    }

    internal async Task<bool> RequestReauthAsync(Customer customer, CancellationToken ct = default)
    {
        if (customer == null || !customer.Active || customer.Deleted || !customer.IsRegistered() || !await _challenges.IsEnabledForPurposeAsync("reauth:" + customer.Id, ct)) return false;
        var phone = await GetVerifiedPhoneAsync(customer.Id, ct);
        if (phone == null || !await _challenges.ConsumeQuotaAsync("reauth-account:" + customer.Id, TimeSpan.FromSeconds((await _challenges.GetOtpSettingsAsync()).EffectiveOtpResendIntervalSeconds()), ct)) return false;
        return await _challenges.IssueCodeAsync(phone, "reauth:" + customer.Id, ct);
    }

    internal async Task<string> ConfirmReauthAsync(Customer customer, string code, CancellationToken ct = default)
    {
        if (customer == null || !customer.Active || customer.Deleted || !customer.IsRegistered() || !await IsVerificationEnabledAsync()) return null;
        var phone = await GetVerifiedPhoneAsync(customer.Id, ct);
        if (phone == null) return null;
        var challenge = await _challenges.ValidateCodeAsync(phone, "reauth:" + customer.Id, code, ct);
        if (challenge == null) return null;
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
        catch (DbUpdateException ex)
        {
            OtpPersistenceDiagnostics.LogUnexpectedFailure(_db, Logger, ex, "reauth-proof");
            await transaction.RollbackAsync(ct);
            _db.ChangeTracker.Clear();
            return null;
        }
    }

    private async Task<SmsOtpChallenge> GetReauthProofAsync(int id, string phone, string proof, CancellationToken ct)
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

    internal async Task<bool> ConfirmPhoneChangeAsync(Customer customer, string phone, string code, string proof, CancellationToken ct = default)
    {
        var canonical = SmsPhoneNormalizer.Normalize(phone);
        if (canonical == null || customer == null || !customer.Active || customer.Deleted ||
            !customer.IsRegistered() || !await IsVerificationEnabledAsync()) return false;
        var binding = await _db.Set<SmsLoginPhone>().FirstOrDefaultAsync(x => x.CustomerId == customer.Id, ct);
        var old = binding?.Phone;
        var grant = old == null ? null : await GetReauthProofAsync(customer.Id, old, proof, ct);
        if (old != null && (grant == null || old == canonical)) return false;
        var challenge = await _challenges.ValidateCodeAsync(canonical, "enroll:" + customer.Id, code, ct);
        if (challenge == null) return false;
        var username = SmsPhoneNormalizer.ToProviderPhone(canonical);
        var exempt = CustomerGuildPolicy.IsExempt(customer);
        var placeholder = "sms-" + canonical[1..] + "@accounts.invalid";
        await using var transaction = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        try
        {
            if (await _db.Set<SmsLoginPhone>().AnyAsync(x => x.Phone == canonical && x.CustomerId != customer.Id, ct) ||
                (!exempt && await _db.Customers.IgnoreQueryFilters().AnyAsync(x => x.Id != customer.Id && x.Username == username, ct)))
                return false;
            // Recheck the old binding under the transaction before consuming proof.
            var current = await _db.Set<SmsLoginPhone>().AsNoTracking().Where(x => x.CustomerId == customer.Id)
                .Select(x => x.Phone).FirstOrDefaultAsync(ct);
            if (current != old) return false;
            var now = DateTime.UtcNow;
            if (grant != null && await _db.Set<SmsOtpChallenge>().Where(x => x.Id == grant.Id && x.Version == grant.Version &&
                x.ExpiresOnUtc > now).ExecuteDeleteAsync(ct) != 1) return false;
            if (await _db.Set<SmsOtpChallenge>().Where(x => x.Id == challenge.Id && x.Version == challenge.Version &&
                x.ExpiresOnUtc > now).ExecuteDeleteAsync(ct) != 1) return false;
            _db.Entry(challenge).State = EntityState.Detached;
            if (binding == null)
            {
                binding = new SmsLoginPhone { CustomerId = customer.Id };
                _db.Set<SmsLoginPhone>().Add(binding);
            }
            binding.Phone = canonical;
            binding.VerifiedOnUtc = now;
            if (!exempt) customer.Username = username;
            if (string.IsNullOrEmpty(customer.Email) || customer.Email.EndsWith("@accounts.invalid", StringComparison.OrdinalIgnoreCase))
                customer.Email = placeholder;
            customer.GenericAttributes.Phone = username;
            // UserManager runs the same native uniqueness checks and the phone username validator.
            var result = await _userManager.UpdateAsync(customer);
            if (!result.Succeeded)
            {
                await transaction.RollbackAsync(ct);
                _db.ChangeTracker.Clear();
                return false;
            }
            await _db.Set<MobileApiSession>().Where(x => x.CustomerId == customer.Id && x.RevokedOnUtc == null)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.RevokedOnUtc, now), ct);
            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return true;
        }
        catch (DbUpdateException ex)
        {
            OtpPersistenceDiagnostics.LogUnexpectedFailure(_db, Logger, ex, "phone-change");
            await transaction.RollbackAsync(ct);
            _db.ChangeTracker.Clear();
            return false;
        }
    }
}
