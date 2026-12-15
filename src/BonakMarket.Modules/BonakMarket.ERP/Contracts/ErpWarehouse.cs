using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

public sealed record ErpWarehouse(string ExternalId, string Code, string Name, string DistributionId);
