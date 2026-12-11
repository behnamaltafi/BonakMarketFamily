#nullable enable
namespace BonakMarket.ERP.Contracts;

/// <summary>A reported success or a result requiring manual reconciliation; no automatic replay is authorized.</summary>
public sealed record ErpSalesWriteResult(
    bool ReportedSuccess, IReadOnlyList<ErpSalesWriteDocument> Documents, string? ErrorCode);
