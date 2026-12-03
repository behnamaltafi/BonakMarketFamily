#nullable enable

namespace BonakMarket.ERP.Contracts;

/// <summary>Internal application result. Only a Linked result carries an external customer identity.</summary>
public sealed record ErpPurchaseCustomerResult(
    ErpPurchaseCustomerStatus Status,
    string? ErrorCode,
    ErpPurchaseCustomerLink? Link);
