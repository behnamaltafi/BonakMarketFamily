#nullable enable
namespace BonakMarket.ERP.Contracts;

/// <summary>ERP-calculated order preview in source monetary units; not a price guarantee.</summary>
public sealed record ErpOrderPreviewLine(int ProductId, decimal Quantity, decimal UnitPrice, decimal Amount,
    decimal Discount, decimal AmountAfterDiscount, decimal AddAmount, decimal NetAmount, bool IsPrize);
