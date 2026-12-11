#nullable enable

using System.ComponentModel.DataAnnotations;

namespace BonakMarket.Identity.Models;

public class PhoneChangeRequest : SmsCodeRequest
{
    [StringLength(64)] public string? ReauthToken { get; set; }
}
