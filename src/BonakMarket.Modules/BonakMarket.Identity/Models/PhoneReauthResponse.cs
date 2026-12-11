#nullable enable

using System.ComponentModel.DataAnnotations;

namespace BonakMarket.Identity.Models;

public sealed record PhoneReauthResponse(string ReauthToken, int ExpiresIn);
