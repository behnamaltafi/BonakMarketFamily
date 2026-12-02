using BonakMarket.Collections;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Models;

/// <summary>Admin-only mapping list and filters.</summary>
public sealed record ErpCustomerMappingsModel(
    IPagedList<ErpCustomerMapping> Rows,
    string CompanyCode,
    int? CustomerId,
    ErpCustomerSyncStatus? Status,
    string ExternalId,
    bool CanUpdate);
