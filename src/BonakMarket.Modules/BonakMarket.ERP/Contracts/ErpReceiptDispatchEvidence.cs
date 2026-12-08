#nullable enable

namespace BonakMarket.ERP.Contracts;

/// <summary>Exact invoice and treasury command recorded before the external receipt POST.</summary>
public sealed record ErpReceiptDispatchEvidence(int InvoiceId, int InvoiceNumber, int BankAccountId,
    decimal Amount, string CurrencyCode, string ReferenceNo);
