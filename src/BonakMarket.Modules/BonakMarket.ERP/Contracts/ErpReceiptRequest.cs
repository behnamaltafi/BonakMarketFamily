#nullable enable
namespace BonakMarket.ERP.Contracts;

/// <summary>Bank deposit receipt against an ERP invoice; group reference is optional.</summary>
public sealed record ErpReceiptRequest(
    string ReferenceNo, DateOnly ReceiptDate, int InvoiceId, int BankAccountId,
    decimal Amount, string AmountCurrencyCode, Guid? OrderReferenceKey = null);
