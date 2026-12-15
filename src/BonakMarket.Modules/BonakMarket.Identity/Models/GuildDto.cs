#nullable enable
using System.ComponentModel.DataAnnotations;

namespace BonakMarket.Identity.Models;

public sealed record GuildDto(int Id, string Code, string Title, bool IsActive);
