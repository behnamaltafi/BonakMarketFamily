#nullable enable

namespace BonakMarket.ERP.Contracts;

/// <summary>Transient comparison of a single native profile field and its ERP value.</summary>
public sealed record ErpProfileField(string Field, string? CurrentValue, string? ErpValue, ErpProfileFieldStatus Status);
