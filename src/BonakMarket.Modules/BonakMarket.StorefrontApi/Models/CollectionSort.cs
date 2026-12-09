namespace BonakMarket.StorefrontApi.Models;

/// <summary>Native display order or localized name order.</summary>
public enum NameSort { Initial, NameAsc, NameDesc, DisplayOrderAsc, DisplayOrderDesc }

/// <summary>Chronological order, newest by default.</summary>
public enum DateSort { Newest, Oldest }

/// <summary>Review order, with newest-first tie breaking.</summary>
public enum ReviewSort { Newest, Oldest, RatingAsc, RatingDesc, MostHelpful }

/// <summary>Order history sorting; amount sorting requires a historical currency code.</summary>
public enum OrderSort { Newest, Oldest, TotalAsc, TotalDesc }

/// <summary>Reward history order, independent of the current balance.</summary>
public enum RewardPointSort { Newest, Oldest, PointsAsc, PointsDesc }
