using BonakMarket.StorefrontApi.Models;

namespace BonakMarket.StorefrontApi.Services;

public sealed record GuestCartMergeResult(int Status, string Code = null, IReadOnlyList<GuestCartConflictDto> Conflicts = null, string Warning = null);
