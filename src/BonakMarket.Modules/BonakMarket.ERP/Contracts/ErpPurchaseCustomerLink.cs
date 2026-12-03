#nullable enable

namespace BonakMarket.ERP.Contracts;

/// <summary>Verified relationship at the time of preparation, bound to one ERP source.</summary>
public sealed record ErpPurchaseCustomerLink(
    int CustomerId,
    int MappingId,
    string CompanyCode,
    string SourceCode,
    string ExternalId,
    string ExternalCode,
    Guid MappingRevision,
    DateTime VerifiedUtc);
