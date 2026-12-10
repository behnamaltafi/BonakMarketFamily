using BonakMarket.Core.Messaging;
using BonakMarket.Identity.Configuration;

namespace BonakMarket.Identity.Models;

[LocalizedDisplay("Plugins.Identity.Customer.Fields.")]
public sealed class IdentityConfigurationModel : ModelBase
{
    [LocalizedDisplay("*OtpLoginEnabled")]
    public bool OtpLoginEnabled { get; set; }

    [LocalizedDisplay("*LoginOtpTemplateKey")]
    public string LoginOtpTemplateKey { get; set; } = CustomerIdentitySettings.DefaultOtpTemplateKey;

    [LocalizedDisplay("*PhoneEnrollmentOtpTemplateKey")]
    public string PhoneEnrollmentOtpTemplateKey { get; set; } = CustomerIdentitySettings.DefaultOtpTemplateKey;

    [LocalizedDisplay("*ReauthenticationOtpTemplateKey")]
    public string ReauthenticationOtpTemplateKey { get; set; } = CustomerIdentitySettings.DefaultOtpTemplateKey;

    public bool UseSeparateOtpTemplates { get; set; }

    public IReadOnlyList<SmsOtpTemplateOption> OtpTemplates { get; set; } = Array.Empty<SmsOtpTemplateOption>();

    [LocalizedDisplay("*OtpResendIntervalSeconds")]
    [System.ComponentModel.DataAnnotations.Range(30, 300)]
    public int OtpResendIntervalSeconds { get; set; } = 60;

    [LocalizedDisplay("*OtpExpirationSeconds")]
    [System.ComponentModel.DataAnnotations.Range(60, 600)]
    public int OtpExpirationSeconds { get; set; } = 300;

    [LocalizedDisplay("*OtpMaxDailyRequests")]
    [System.ComponentModel.DataAnnotations.Range(1, 50)]
    public int OtpMaxDailyRequests { get; set; } = 20;

    [LocalizedDisplay("*OtpMaxVerificationAttempts")]
    [System.ComponentModel.DataAnnotations.Range(1, 5)]
    public int OtpMaxVerificationAttempts { get; set; } = 5;

    /// <summary>Access token lifetime in minutes.</summary>
    [LocalizedDisplay("*AccessTokenLifetimeMinutes")]
    [System.ComponentModel.DataAnnotations.Range(1, CustomerIdentitySettings.MaxAccessTokenLifetimeMinutes)]
    public int AccessTokenLifetimeMinutes { get; set; } = CustomerIdentitySettings.DefaultAccessTokenLifetimeMinutes;

    /// <summary>Absolute refresh session lifetime in days.</summary>
    [LocalizedDisplay("*RefreshTokenLifetimeDays")]
    [System.ComponentModel.DataAnnotations.Range(1, CustomerIdentitySettings.MaxRefreshTokenLifetimeDays)]
    public int RefreshTokenLifetimeDays { get; set; } = CustomerIdentitySettings.DefaultRefreshTokenLifetimeDays;

    [LocalizedDisplay("*SmsAsPrimaryLogin")]
    public bool SmsAsPrimaryLogin { get; set; }
}
