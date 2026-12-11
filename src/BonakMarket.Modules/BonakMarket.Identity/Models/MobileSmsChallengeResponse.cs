#nullable enable
using System.ComponentModel.DataAnnotations;

namespace BonakMarket.Identity.Models;

public sealed record MobileSmsChallengeResponse(string ChallengeId, int ExpiresIn, int ResendAfter, string MaskedPhone);
