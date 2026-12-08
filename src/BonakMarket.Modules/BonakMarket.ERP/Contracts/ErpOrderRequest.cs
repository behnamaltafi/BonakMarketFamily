#nullable enable
namespace BonakMarket.ERP.Contracts;

/// <summary>Source-scoped order with a stable reference and quantities in the ERP smallest unit.</summary>
public sealed record ErpOrderRequest(
    Guid ReferenceKey,
    string ReferenceNo,
    DateOnly OrderDate,
    int CustomerId,
    IReadOnlyList<ErpOrderLine> Lines,
    int? StockId = null,
    int? OrderTypeId = null,
    int? PaymentUsanceId = null,
    int? SalesmanId = null,
    string? Comment = null,
    int? DiscountTypeId = null,
    string? AmountCurrencyCode = null);
