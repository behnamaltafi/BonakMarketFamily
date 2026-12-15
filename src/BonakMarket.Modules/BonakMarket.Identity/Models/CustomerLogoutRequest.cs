#nullable enable

using System.ComponentModel.DataAnnotations;

namespace BonakMarket.Identity.Models;

public sealed class CustomerLogoutRequest
{
    [StringLength(128)] public string? RefreshToken { get; set; }
}
