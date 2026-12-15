using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BonakMarket.Events;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Messaging;
using BonakMarket.Identity.Configuration;
using BonakMarket.Identity.Domain;
using BonakMarket.Identity.Security;
using BonakMarket.Core.Stores;
using BonakMarket.Identity.Contracts;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Identity.Services;

/// <summary>
/// Unifies mobile-number login and post-verification Customer registration.
/// Never trusts an unverified Customer.GenericAttributes.Phone value.
/// </summary>
public sealed class SmsOtpLoginService : ISmsOtpLoginService
{
    private readonly SmartDbContext _db;
    private readonly ISettingFactory _settings;
    private readonly IStorefrontSmsProfileService _profile;
    private readonly MobileOtpChallengeTicket _mobileTicket;
    private readonly UserManager<Customer> _userManager;
    private readonly SignInManager<Customer> _signInManager;
    private readonly IEventPublisher _events;
    private readonly SmsOtpQuotaService _quotas;
    private readonly SmsOtpChallengeService _challenges;
    private readonly IOutboxPublisher _outbox;
    private readonly IStoreContext _storeContext;

    public SmsOtpLoginService(
        SmartDbContext db,
        ISettingFactory settings,
        IStorefrontSmsProfileService profile,
        IDataProtectionProvider protection,
        UserManager<Customer> userManager,
        SignInManager<Customer> signInManager,
        IEventPublisher events,
        SmsOtpQuotaService quotas,
        SmsOtpChallengeService challenges,
        IOutboxPublisher outbox,
        IStoreContext storeContext)
    {
        _db = db;
        _settings = settings;
        _profile = profile;
        _mobileTicket = new MobileOtpChallengeTicket(protection);
        _userManager = userManager;
        _signInManager = signInManager;
        _events = events;
        _quotas = quotas;
        _challenges = challenges;
        _outbox = outbox;
        _storeContext = storeContext;
    }

    public ILogger Logger { get; set; } = NullLogger.Instance;

    public Task<bool> IsEnabledAsync() => _challenges.IsEnabledForPurposeAsync("login");
    public async Task<bool> IsVerificationEnabledAsync() => (await GetOtpSettingsAsync()).OtpLoginEnabled;
    public Task<bool> IsEnrollmentEnabledAsync() => _challenges.IsEnabledForPurposeAsync("enroll:");
    public Task<bool> IsReauthenticationEnabledAsync() => _challenges.IsEnabledForPurposeAsync("reauth:");

    public Task<CustomerIdentitySettings> GetOtpSettingsAsync()
        => _settings.LoadSettingsAsync<CustomerIdentitySettings>();

    public Task<string> GetVerifiedPhoneAsync(int customerId, CancellationToken ct = default)
        => _profile.GetVerifiedPhoneAsync(customerId, ct);

    public Task<bool> RequestEnrollmentCodeAsync(Customer customer, string phone, CancellationToken ct = default)
        => RequestPhoneChangeAsync(customer, phone, null, ct);

    public async Task<bool> RequestPhoneChangeAsync(Customer customer, string phone, string proof, CancellationToken ct = default)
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
        if (existing != null && (existing == canonical || await _challenges.GetReauthProofAsync(customer.Id, existing, proof, ct) == null))
            return false;
        if (!CustomerGuildPolicy.IsExempt(customer) &&
            await _db.Customers.IgnoreQueryFilters().AnyAsync(x => x.Id != customer.Id && x.Username == SmsPhoneNormalizer.ToProviderPhone(canonical), ct))
            return false;

        if (!await _quotas.ConsumeEnrollmentQuotaAsync(customer.Id, ct))
        {
            return false;
        }

        return await _challenges.IssueCodeAsync(canonical, "enroll:" + customer.Id, ct);
    }

    public async Task RequestLoginCodeAsync(string phone, CancellationToken ct = default)
    {
        var canonical = SmsPhoneNormalizer.Normalize(phone);
        if (canonical is null || !await _challenges.IsEnabledForPurposeAsync("login", ct))
        {
            return;
        }

        var policy = await GetOtpSettingsAsync();
        // Quota applies to every valid phone before checking account eligibility.
        if (!await _quotas.ConsumeQuotaAsync("login-phone:" + canonical,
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
            if (!await CanLoginAsync(customer))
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

    public async Task<bool> RequestReauthAsync(Customer customer, CancellationToken ct = default)
    {
        if (customer == null || !customer.Active || customer.Deleted || !customer.IsRegistered() || !await _challenges.IsEnabledForPurposeAsync("reauth:" + customer.Id, ct)) return false;
        var phone = await GetVerifiedPhoneAsync(customer.Id, ct);
        if (phone == null || !await _quotas.ConsumeQuotaAsync("reauth-account:" + customer.Id, TimeSpan.FromSeconds((await GetOtpSettingsAsync()).EffectiveOtpResendIntervalSeconds()), ct)) return false;
        return await _challenges.IssueCodeAsync(phone, "reauth:" + customer.Id, ct);
    }

    public async Task<string> ConfirmReauthAsync(Customer customer, string code, CancellationToken ct = default)
    {
        if (customer == null || !customer.Active || customer.Deleted || !customer.IsRegistered() || !await IsVerificationEnabledAsync()) return null;
        var phone = await GetVerifiedPhoneAsync(customer.Id, ct);
        if (phone == null) return null;
        var challenge = await _challenges.ValidateCodeAsync(phone, "reauth:" + customer.Id, code, ct);
        if (challenge == null) return null;
        return await _challenges.CreateReauthProofAsync(customer, phone, challenge, ct);
    }

    public async Task<bool> ConfirmPhoneChangeAsync(Customer customer, string phone, string code, string proof, CancellationToken ct = default)
    {
        var canonical = SmsPhoneNormalizer.Normalize(phone);
        if (canonical == null || customer == null || !customer.Active || customer.Deleted ||
            !customer.IsRegistered() || !await IsVerificationEnabledAsync()) return false;
        var binding = await _db.Set<SmsLoginPhone>().FirstOrDefaultAsync(x => x.CustomerId == customer.Id, ct);
        var old = binding?.Phone;
        var grant = old == null ? null : await _challenges.GetReauthProofAsync(customer.Id, old, proof, ct);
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
        catch (DbUpdateException) { await transaction.RollbackAsync(ct); _db.ChangeTracker.Clear(); return false; }
    }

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
            if (!await CanLoginAsync(customer))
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
        await using (var transaction = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct))
        {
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
                    // Stage the durable fact with the new identity and consumed OTP.
                    // Existing sign-ins and enrollments do not produce registration messages.
                    var registration = new CustomerRegistrationCommittedMessage(
                        customer.Id, customer.CustomerGuid, _storeContext.CurrentStore.Id).CreateEnvelope();
                    _outbox.Enqueue(registration, MessageDestinations.Local);
                    await _db.SaveChangesAsync(ct);

                    if (!await _db.Set<SmsLoginPhone>().AsNoTracking().AnyAsync(
                            x => x.CustomerId == customer.Id && x.Phone == canonical, ct) ||
                        !await _db.Set<OutboxMessage>().AsNoTracking().AnyAsync(
                            x => x.MessageId == registration.MessageId && x.MessageType == registration.MessageType &&
                                x.MessageVersion == registration.MessageVersion && x.Source == registration.Source &&
                                x.StoreId == registration.StoreId && x.CorrelationId == registration.CorrelationId &&
                                x.PartitionKey == registration.PartitionKey && x.Payload == registration.Payload &&
                                x.Destination == MessageDestinations.Local && x.Status == OutboxStatus.Pending, ct))
                    {
                        throw new InvalidOperationException("Registration and its durable event were not saved together.");
                    }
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
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync(ct);
                _db.ChangeTracker.Clear();
                return null;
            }
        }

        // A subscriber failure cannot undo the committed customer and consumed OTP.
        // Do not retry native events: some subscribers may already have completed.
        if (binding is null)
        {
            var customerId = customer.Id;
            try
            {
                await _events.PublishAsync(new CustomerRegisteredEvent { Customer = customer });
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Post-commit customer registration event failed for customer {CustomerId}.", customerId);
                _db.ChangeTracker.Clear();
                customer = await _db.Customers.IncludeCustomerRoles()
                    .FirstOrDefaultAsync(x => x.Id == customerId, ct);
                if (!await CanLoginAsync(customer))
                {
                    return null;
                }
            }
        }

        return customer;
    }

    private async Task<bool> CanLoginAsync(Customer customer)
    {
        if (customer is null || !customer.Active || customer.Deleted || !customer.IsRegistered())
            return false;

        return await _signInManager.CanSignInAsync(customer) &&
            (!_userManager.SupportsUserLockout || !await _userManager.IsLockedOutAsync(customer)) &&
            (!_userManager.SupportsUserTwoFactor || !await _userManager.GetTwoFactorEnabledAsync(customer));
    }

    public Task<bool> IsProfileIncompleteAsync(int customerId, CancellationToken ct = default)
        => _profile.IsProfileIncompleteAsync(customerId, ct);

    public Task<int> GetLoginRetryAfterAsync(string phone, CancellationToken ct = default)
        => _quotas.GetLoginRetryAfterAsync(phone, ct);

}
