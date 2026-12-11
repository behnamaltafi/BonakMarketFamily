#nullable enable

using System.ComponentModel.DataAnnotations;

namespace BonakMarket.Identity.Models;

public sealed record PhoneChangeResponse(string Code, bool ReloginRequired);
