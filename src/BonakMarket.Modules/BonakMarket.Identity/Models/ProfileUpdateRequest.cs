#nullable enable
using System.ComponentModel.DataAnnotations;

namespace BonakMarket.Identity.Models;

public sealed class ProfileUpdateRequest
{
    [StringLength(225)] public string? FirstName { get; set; }
    [StringLength(225)] public string? LastName { get; set; }
    [EmailAddress, StringLength(500)] public string? Email { get; set; }
    [StringLength(10)] public string? NationalCode { get; set; }
    public int? GuildId { get; set; }
}
