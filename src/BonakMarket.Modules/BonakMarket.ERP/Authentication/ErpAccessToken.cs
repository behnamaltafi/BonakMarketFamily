namespace BonakMarket.ERP.Authentication;

public sealed record ErpAccessToken(string Authorization, DateTimeOffset ExpiresAt);
