#nullable enable
namespace BonakMarket.ERP.Contracts;

/// <summary>Durable attempt metadata; Pending and ReviewRequired must never be automatically replayed.</summary>
public sealed record ErpSalesWriteStatus(Guid CorrelationId, string Operation, string Status, string? ErrorCode, DateTime StartedUtc, DateTime? FinishedUtc);
