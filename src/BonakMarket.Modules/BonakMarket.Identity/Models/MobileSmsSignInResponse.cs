#nullable enable
using System.ComponentModel.DataAnnotations;

namespace BonakMarket.Identity.Models;

public sealed record MobileSmsSignInResponse(string AccessToken, string RefreshToken, string TokenType,
    int ExpiresIn, bool ProfileRequired, string[] MissingRequiredFields);
