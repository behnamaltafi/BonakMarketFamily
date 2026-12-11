#nullable enable

using System.ComponentModel.DataAnnotations;

namespace BonakMarket.Identity.Models;

/// <summary>Requests a code for a mobile number.</summary>
public class SmsCodeRequest
{
    /// <summary>Gets or sets the Iranian mobile number in local or international format.</summary>
    [Required, StringLength(20)]
    public string Phone { get; set; } = string.Empty;
}
