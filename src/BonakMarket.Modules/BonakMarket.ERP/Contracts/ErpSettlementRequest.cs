#nullable enable
namespace BonakMarket.ERP.Contracts;

/// <summary>Explicit settlement of an existing ERP receipt against an invoice number.</summary>
public sealed record ErpSettlementRequest(
    int ReceiptNumber, int InvoiceNumber, int SettlementTypeCode, int DistributionCenterCode,
    int ReferenceId, decimal Amount, DateOnly Date, string SalesOfficeName, string AmountCurrencyCode);
