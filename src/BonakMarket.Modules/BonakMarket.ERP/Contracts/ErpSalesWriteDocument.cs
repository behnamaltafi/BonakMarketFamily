#nullable enable
namespace BonakMarket.ERP.Contracts;

/// <summary>Document identifiers reported by the ERP, not independently reconciled.</summary>
public sealed record ErpSalesWriteDocument(int Id, string Number, string? DocumentType);
