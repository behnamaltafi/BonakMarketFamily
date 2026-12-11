#nullable enable

using System.ComponentModel.DataAnnotations;

namespace BonakMarket.Identity.Models;

public sealed class MobileRefreshRequest
{
    [Required, StringLength(128)]
    public string RefreshToken { get; set; } = string.Empty;
}
