#nullable enable
using System.ComponentModel.DataAnnotations;

namespace BonakMarket.Identity.Models;

public sealed record CustomerProfileDto(int Id, string? Username, string? FirstName, string? LastName, string? Email, string? Phone, bool ProfileRequired,
    string? NationalCode, GuildDto? Guild, string[] MissingRequiredFields);
