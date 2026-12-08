#nullable enable
namespace BonakMarket.ERP.Contracts;

/// <summary>Bounded distribution exit report query.</summary>
public sealed record ErpDistributionExitQuery(
    int DistributionCenterCode, int FiscalYear, int FromDistributionNumber, int ToDistributionNumber, string Status);
