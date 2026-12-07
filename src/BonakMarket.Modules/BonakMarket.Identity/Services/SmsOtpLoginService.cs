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

/// <summary>
/// Unifies mobile-number login and post-verification Customer registration.
/// Never trusts an unverified Customer.GenericAttributes.Phone value.
/// </summary>
public sealed class SmsOtpLoginService(
    SmartDbContext _db,
    ISettingFactory _settings,
    IStorefrontSmsProfileService _profile,
    IDataProtectionProvider protection,
    UserManager<Customer> _userManager,
    SignInManager<Customer> _signInManager,
    IEventPublisher _events,
    OtpChallengeService _challenges,
    PhoneVerificationService _phoneVerification) : ISmsOtpLoginService
{
    /// <summary>Gets or sets the native contextual logger.</summary>
    public ILogger Logger { get; set; } = NullLogger.Instance;

    private readonly MobileOtpChallengeTicket _mobileTicket = new(protection);

    public Task<bool> IsEnabledAsync() => _challenges.IsEnabledForPurposeAsync("login");

    public async Task<bool> IsVerificationEnabledAsync() => (await GetOtpSettingsAsync()).OtpLoginEnabled;

    public Task<bool> IsEnrollmentEnabledAsync() => _challenges.IsEnabledForPurposeAsync("enroll:");

    public Task<bool> IsReauthenticationEnabledAsync() => _challenges.IsEnabledForPurposeAsync("reauth:");

    public Task<CustomerIdentitySettings> GetOtpSettingsAsync()
        => _challenges.GetOtpSettingsAsync();

    public Task<string> GetVerifiedPhoneAsync(int customerId, CancellationToken ct = default)
        => _profile.GetVerifiedPhoneAsync(customerId, ct);

    public Task<bool> RequestEnrollmentCodeAsync(Customer customer, string phone, CancellationToken ct = default)
        => RequestPhoneChangeAsync(customer, phone, null, ct);

    public Task<bool> RequestPhoneChangeAsync(Customer customer, string phone, string proof, CancellationToken ct = default)
        => _phoneVerification.RequestPhoneChangeAsync(customer, phone, proof, ct);

    public async Task RequestLoginCodeAsync(string phone, CancellationToken ct = default)
    {
        var canonical = SmsPhoneNormalizer.Normalize(phone);
        if (canonical is null || !await _challenges.IsEnabledForPurposeAsync("login", ct))
        {
            return;
        }

        var policy = await GetOtpSettingsAsync();
        // Quota applies to every valid phone before checking account eligibility.
        if (!await _challenges.ConsumeQuotaAsync("login-phone:" + canonical,
            TimeSpan.FromSeconds(policy.EffectiveOtpResendIntervalSeconds()), ct, reportLimits: true))
            throw new OtpFlowException("otp_request_conflict", 1);

        // Same public response for known/unknown numbers. Unknown numbers receive an OTP
        // so they can register only AFTER proving possession of that mobile number.
        var binding = await _db.Set<SmsLoginPhone>().AsNoTracking()
            .FirstOrDefaultAsync(x => x.Phone == canonical, ct);
        if (binding is null)
        {
            var customerSettings = await _settings.LoadSettingsAsync<CustomerSettings>();
            if (customerSettings.UserRegistrationType != UserRegistrationType.Standard)
            {
                return;
            }
        }
        else
        {
            var customer = await _db.Customers.IncludeCustomerRoles().FirstOrDefaultAsync(
                x => x.Id == binding.CustomerId, ct);
            if (customer is null || !customer.Active || customer.Deleted || !customer.IsRegistered() ||
                !await _signInManager.CanSignInAsync(customer) ||
                (_userManager.SupportsUserLockout && await _userManager.IsLockedOutAsync(customer)) ||
                (_userManager.SupportsUserTwoFactor && await _userManager.GetTwoFactorEnabledAsync(customer)))
            {
                return;
            }
        }

        await _challenges.IssueCodeAsync(canonical, "login", ct);
    }

    /// <summary>Reuses the existing per-phone quota and active login challenge, including resend suppression.</summary>
    public async Task<string> RequestMobileChallengeAsync(string canonicalPhone, CancellationToken ct)
    {
        await RequestLoginCodeAsync(canonicalPhone, ct);
        var now = DateTime.UtcNow;
        var policy = await GetOtpSettingsAsync();
        var attempts = policy.EffectiveOtpMaxVerificationAttempts();
        var sent = await _db.Set<SmsOtpChallenge>().AsNoTracking()
            .Where(x => x.Phone == canonicalPhone && x.Purpose == "login" && x.ExpiresOnUtc > now &&
                x.FailedAttempts < attempts)
            .Select(x => (DateTime?)x.LastSentOnUtc).SingleOrDefaultAsync(ct);
        return _mobileTicket.Create(canonicalPhone, sent?.Ticks ?? 0, policy.EffectiveOtpExpirationSeconds());
    }

    public Task<Customer> ConfirmMobileLoginAsync(string ticket, string code, CancellationToken ct)
        => _mobileTicket.TryRead(ticket, out var phone, out var sentTicks)
            ? ConfirmLoginCoreAsync(phone, code, sentTicks, ct)
            : Task.FromResult<Customer>(null);

    public Task<bool> ConfirmEnrollmentAsync(Customer customer, string phone, string code, CancellationToken ct = default)
        => ConfirmPhoneChangeAsync(customer, phone, code, null, ct);

    public Task<bool> RequestReauthAsync(Customer customer, CancellationToken ct = default)
        => _phoneVerification.RequestReauthAsync(customer, ct);

    public Task<string> ConfirmReauthAsync(Customer customer, string code, CancellationToken ct = default)
        => _phoneVerification.ConfirmReauthAsync(customer, code, ct);

    public Task<bool> ConfirmPhoneChangeAsync(Customer customer, string phone, string code, string proof, CancellationToken ct = default)
        => _phoneVerification.ConfirmPhoneChangeAsync(customer, phone, code, proof, ct);

    /// <summary>
    /// One OTP works for BOTH sign-in and sign-up. Unbound numbers create a native
    /// Customer after code verification, never before it. Existing accounts are
    /// matched exclusively through the verified phone binding (no untrusted profile-phone lookup).
    /// </summary>
    public Task<Customer> ConfirmLoginAsync(string phone, string code, CancellationToken ct = default)
        => ConfirmLoginCoreAsync(phone, code, null, ct);

    private async Task<Customer> ConfirmLoginCoreAsync(string phone, string code, long? sentTicks, CancellationToken ct)
    {
        var canonical = SmsPhoneNormalizer.Normalize(phone);
        if (canonical is null || !await IsVerificationEnabledAsync())
        {
            return null;
        }

        var binding = await _db.Set<SmsLoginPhone>().AsNoTracking()
            .FirstOrDefaultAsync(x => x.Phone == canonical, ct);

        Customer customer = null;
        CustomerSettings customerSettings = null;
        CustomerRole registeredRole = null;
        string username = null;
        string internalEmail = null;

        if (binding is not null)
        {
            customer = await _db.Customers.IncludeCustomerRoles()
                .FirstOrDefaultAsync(x => x.Id == binding.CustomerId, ct);
            if (customer is null || customer.Deleted || !customer.Active || !customer.IsRegistered() ||
                !await _signInManager.CanSignInAsync(customer) ||
                (_userManager.SupportsUserLockout && await _userManager.IsLockedOutAsync(customer)) ||
                (_userManager.SupportsUserTwoFactor && await _userManager.GetTwoFactorEnabledAsync(customer)))
            {
                return null;
            }
        }
        else
        {
            customerSettings = await _settings.LoadSettingsAsync<CustomerSettings>();
            // Respect native shop registration policy. Never bypass email validation,
            // disabled registrations or administrator approval through the OTP path.
            if (customerSettings.UserRegistrationType != UserRegistrationType.Standard)
            {
                return null;
            }

            username = SmsPhoneNormalizer.ToProviderPhone(canonical);
            // BonakMarket's native IUserValidator requires Email, even for passwordless
            // users. Reserved .invalid is never a deliverable email address.
            internalEmail = "sms-" + canonical[1..] + "@accounts.invalid";

            // Do not hijack legacy customers merely because their username/phone matches.
            // They must explicitly bind this mobile while signed in to their existing account.
            if (await _db.Customers.IgnoreQueryFilters().AnyAsync(
                x => x.Username == username || x.Email == internalEmail, ct))
            {
                return null;
            }

            registeredRole = await _db.CustomerRoles.FirstOrDefaultAsync(
                x => x.SystemName == SystemCustomerRoleNames.Registered, ct);
            if (registeredRole is null)
            {
                return null;
            }
        }

        var challenge = await _challenges.ValidateCodeAsync(canonical, "login", code, ct, sentTicks);
        if (challenge is null)
        {
            return null;
        }

        // Consume the code atomically before adding the new Customer and phone binding.
        // The transaction rolls everything back if account creation fails.
        await using var transaction = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        try
        {
            if (binding != null && !await _db.Set<SmsLoginPhone>().AsNoTracking()
                .AnyAsync(x => x.CustomerId == binding.CustomerId && x.Phone == canonical, ct))
            {
                await transaction.RollbackAsync(ct);
                return null;
            }
            var deleted = await _db.Set<SmsOtpChallenge>()
                .Where(x => x.Id == challenge.Id && x.Version == challenge.Version &&
                    x.ExpiresOnUtc > DateTime.UtcNow)
                .ExecuteDeleteAsync(ct);
            if (deleted != 1)
            {
                await transaction.RollbackAsync(ct);
                return null;
            }

            _db.Entry(challenge).State = EntityState.Detached;
            if (binding is null)
            {
                var now = DateTime.UtcNow;
                customer = new Customer
                {
                    Username = username,
                    Email = internalEmail,
                    Active = true,
                    CreatedOnUtc = now,
                    LastActivityDateUtc = now
                };

                customer.CustomerRoleMappings.Add(new CustomerRoleMapping
                {
                    CustomerRoleId = registeredRole.Id,
                    CustomerRole = registeredRole
                });

                var extraRoleId = customerSettings.RegisterCustomerRoleId ?? 0;
                if (extraRoleId != 0 && extraRoleId != registeredRole.Id)
                {
                    var extraRole = await _db.CustomerRoles.FirstOrDefaultAsync(
                        x => x.Id == extraRoleId && x.Active, ct);
                    if (extraRole is not null)
                    {
                        customer.CustomerRoleMappings.Add(new CustomerRoleMapping
                        {
                            CustomerRoleId = extraRole.Id,
                            CustomerRole = extraRole
                        });
                    }
                }

                var result = await _userManager.CreateAsync(customer);
                if (!result.Succeeded)
                {
                    await transaction.RollbackAsync(ct);
                    return null;
                }

                customer.GenericAttributes.Phone = username;

                _db.Set<SmsLoginPhone>().Add(new SmsLoginPhone
                {
                    CustomerId = customer.Id,
                    Phone = canonical,
                    VerifiedOnUtc = now
                    // ProfileCompletedOnUtc remains null until the new user confirms details.
                });
                await _db.SaveChangesAsync(ct);
            }

            if (binding != null && !CustomerGuildPolicy.IsExempt(customer))
            {
                var expected = SmsPhoneNormalizer.ToProviderPhone(canonical);
                if (customer.Username != expected)
                {
                    if (await _db.Customers.IgnoreQueryFilters().AnyAsync(x => x.Id != customer.Id && x.Username == expected, ct))
                    {
                        await transaction.RollbackAsync(ct);
                        _db.ChangeTracker.Clear();
                        return null;
                    }
                    customer.Username = expected;
                    var update = await _userManager.UpdateAsync(customer);
                    if (!update.Succeeded)
                    {
                        await transaction.RollbackAsync(ct);
                        _db.ChangeTracker.Clear();
                        return null;
                    }
                }
            }
            await transaction.CommitAsync(ct);
            if (binding is null)
            {
                await _events.PublishAsync(new CustomerRegisteredEvent { Customer = customer });
            }
            return customer;
        }
        catch (DbUpdateException ex)
        {
            OtpPersistenceDiagnostics.LogUnexpectedFailure(_db, Logger, ex, "login");
            await transaction.RollbackAsync(ct);
            _db.ChangeTracker.Clear();
            return null;
        }
    }

    public Task<bool> IsProfileIncompleteAsync(int customerId, CancellationToken ct = default)
        => _profile.IsProfileIncompleteAsync(customerId, ct);

    public Task<int> GetLoginRetryAfterAsync(string phone, CancellationToken ct = default)
        => _challenges.GetLoginRetryAfterAsync(phone, ct);
}
