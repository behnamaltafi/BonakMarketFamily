using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

public sealed record ErpCategory(string ExternalId, string ParentExternalId, string Name, string Path);
