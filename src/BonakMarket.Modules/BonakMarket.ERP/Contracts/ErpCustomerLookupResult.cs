using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

/// <summary>Candidate data is transient and for trusted server-side review only.</summary>
public sealed record ErpCustomerLookupResult(ErpCustomerMapping Mapping, IReadOnlyList<ErpCustomer> Candidates);
