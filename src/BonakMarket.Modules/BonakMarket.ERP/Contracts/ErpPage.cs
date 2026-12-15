using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

public sealed record ErpPage<T>(IReadOnlyList<T> Items);
