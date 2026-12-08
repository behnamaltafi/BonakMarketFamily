#nullable enable

namespace BonakMarket.ERP.Contracts;

/// <summary>Durable command status and its associated evidence.</summary>
public sealed record ErpSalesEvidenceResult(ErpSalesWriteStatus Status, ErpSalesWriteEvidence Evidence);
