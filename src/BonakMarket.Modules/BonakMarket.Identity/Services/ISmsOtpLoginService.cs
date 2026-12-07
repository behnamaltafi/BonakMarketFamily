#nullable enable

using BonakMarket.Core.Identity;

namespace BonakMarket.Identity.Services;

/// <summary>
/// Shared OTP operations for storefront forms and the JSON API.
/// </summary>
public interface ISmsOtpLoginService
{
    /// <summary>Checks whether SMS and OTP login are enabled.</summary>
    Task<bool> IsEnabledAsync();
    /// <summary>Checks whether phone verification is enabled.</summary>
    Task<bool> IsVerificationEnabledAsync() => IsEnabledAsync();
    /// <summary>Checks whether phone enrollment is available.</summary>
    Task<bool> IsEnrollmentEnabledAsync() => IsEnabledAsync();
    /// <summary>Checks whether OTP reauthentication is available.</summary>
    Task<bool> IsReauthenticationEnabledAsync() => IsEnabledAsync();

    /// <summary>Loads the current OTP policy.</summary>
    Task<BonakMarket.Identity.Configuration.CustomerIdentitySettings> GetOtpSettingsAsync();
    /// <summary>Issues a mobile challenge ticket for the supplied canonical phone.</summary>
    Task<string> RequestMobileChallengeAsync(string canonicalPhone, CancellationToken ct);
    /// <summary>Confirms a mobile challenge and returns the authenticated customer when successful.</summary>
    Task<Customer?> ConfirmMobileLoginAsync(string ticket, string code, CancellationToken ct);

    /// <summary>Gets the authenticated account's verified mobile number.</summary>
    Task<string?> GetVerifiedPhoneAsync(int customerId, CancellationToken ct = default);

    /// <summary>Requests verification of a mobile number for an existing account.</summary>
    Task<bool> RequestEnrollmentCodeAsync(Customer customer, string phone, CancellationToken ct = default);

    /// <summary>Requests reauthentication using the verified phone.</summary>
    Task<bool> RequestReauthAsync(Customer customer, CancellationToken ct = default);
    /// <summary>Verifies the reauthentication code and returns a proof when successful.</summary>
    Task<string?> ConfirmReauthAsync(Customer customer, string code, CancellationToken ct = default);
    /// <summary>Requests verification of a new phone number.</summary>
    Task<bool> RequestPhoneChangeAsync(Customer customer, string phone, string? proof, CancellationToken ct = default);
    /// <summary>Confirms the requested phone change after verification.</summary>
    Task<bool> ConfirmPhoneChangeAsync(Customer customer, string phone, string code, string? proof, CancellationToken ct = default);

    /// <summary>Requests a login code without disclosing whether the number is registered.</summary>
    Task RequestLoginCodeAsync(string phone, CancellationToken ct = default);

    /// <summary>Verifies and binds a mobile number to its authenticated account.</summary>
    Task<bool> ConfirmEnrollmentAsync(Customer customer, string phone, string code, CancellationToken ct = default);

    /// <summary>Whether a verified phone account has not yet completed its onboarding profile.</summary>
    Task<bool> IsProfileIncompleteAsync(int customerId, CancellationToken ct = default);

    /// <summary>Consumes a login code, creating a native Customer on first use if registration is enabled.</summary>
    Task<Customer?> ConfirmLoginAsync(string phone, string code, CancellationToken ct = default);

}
