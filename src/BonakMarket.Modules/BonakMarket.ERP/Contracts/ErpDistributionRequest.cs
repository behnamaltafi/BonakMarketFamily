#nullable enable
namespace BonakMarket.ERP.Contracts;

/// <summary>Explicit distribution registration for exactly one ERP invoice or voucher.</summary>
public sealed record ErpDistributionRequest(
    DateOnly Date, string DistributorCode, string TruckCode, string DriverCode,
    int DistributionCenterCode, string SalesOfficeName, int? VoucherNumber, int? InvoiceNumber, int DistributionPath);
