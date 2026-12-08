#nullable enable

namespace BonakMarket.ERP.Contracts;

/// <summary>Expected quantity in the smallest ERP unit, aggregated by external product.</summary>
public sealed record ErpOrderQuantity(int ProductId, decimal Quantity);
