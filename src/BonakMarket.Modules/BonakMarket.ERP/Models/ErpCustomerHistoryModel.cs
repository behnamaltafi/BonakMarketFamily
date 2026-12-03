using BonakMarket.Collections;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Models;

/// <summary>Admin history, limited to non-payload execution metadata.</summary>
public sealed record ErpCustomerHistoryModel(int MappingId, string Status, IPagedList<ErpSyncRun> Rows);
