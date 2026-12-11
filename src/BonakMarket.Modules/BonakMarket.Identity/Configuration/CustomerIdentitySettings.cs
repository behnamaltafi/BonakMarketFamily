using BonakMarket.Core.Configuration;
namespace BonakMarket.Identity.Configuration;
public sealed class CustomerIdentitySettings : ISettings
{
    public const string DefaultOtpTemplateKey = "LOGINOTP";

    public string LoginOtpTemplateKey { get; set; } = DefaultOtpTemplateKey;
    public string PhoneEnrollmentOtpTemplateKey { get; set; } = DefaultOtpTemplateKey;
    public string ReauthenticationOtpTemplateKey { get; set; } = DefaultOtpTemplateKey;

    public static string EffectiveTemplateKey(string key)
        => string.IsNullOrWhiteSpace(key) ? DefaultOtpTemplateKey : key.Trim().ToUpperInvariant();

    public string GetOtpTemplateKey(string purpose)
    {
        if (purpose == "login") return EffectiveTemplateKey(LoginOtpTemplateKey);
        if (purpose?.StartsWith("enroll:", StringComparison.Ordinal) == true)
            return EffectiveTemplateKey(PhoneEnrollmentOtpTemplateKey);
        if (purpose?.StartsWith("reauth:", StringComparison.Ordinal) == true)
            return EffectiveTemplateKey(ReauthenticationOtpTemplateKey);
        throw new ArgumentException("Unknown OTP purpose.", nameof(purpose));
    }

    public int OtpResendIntervalSeconds { get; set; } = 60;
    public int EffectiveOtpResendIntervalSeconds() => Math.Clamp(OtpResendIntervalSeconds, 30, 300);
    public int OtpExpirationSeconds { get; set; } = 300;
    public int EffectiveOtpExpirationSeconds() => Math.Clamp(OtpExpirationSeconds, 60, 600);
    public int OtpMaxDailyRequests { get; set; } = 20;
    public int EffectiveOtpMaxDailyRequests() => Math.Clamp(OtpMaxDailyRequests, 1, 50);
    public int OtpMaxVerificationAttempts { get; set; } = 5;
    public int EffectiveOtpMaxVerificationAttempts() => Math.Clamp(OtpMaxVerificationAttempts, 1, 5);

    /// <summary>Default access token lifetime in minutes.</summary>
    public const int DefaultAccessTokenLifetimeMinutes = 10;
    /// <summary>Maximum access token lifetime in minutes.</summary>
    public const int MaxAccessTokenLifetimeMinutes = 60;
    /// <summary>Default absolute refresh session lifetime in days.</summary>
    public const int DefaultRefreshTokenLifetimeDays = 30;
    /// <summary>Maximum absolute refresh session lifetime in days.</summary>
    public const int MaxRefreshTokenLifetimeDays = 90;

    /// <summary>Access token lifetime in minutes.</summary>
    public int AccessTokenLifetimeMinutes { get; set; } = DefaultAccessTokenLifetimeMinutes;
    /// <summary>Absolute lifetime of newly created refresh sessions in days.</summary>
    public int RefreshTokenLifetimeDays { get; set; } = DefaultRefreshTokenLifetimeDays;

    /// <summary>Bounds the persisted access lifetime to the supported range.</summary>
    public int EffectiveAccessTokenLifetimeMinutes() => Math.Clamp(AccessTokenLifetimeMinutes, 1, MaxAccessTokenLifetimeMinutes);
    /// <summary>Bounds the persisted refresh lifetime to the supported range.</summary>
    public int EffectiveRefreshTokenLifetimeDays() => Math.Clamp(RefreshTokenLifetimeDays, 1, MaxRefreshTokenLifetimeDays);

    public bool OtpLoginEnabled { get; set; }
    public bool SmsAsPrimaryLogin { get; set; } = true;
}
