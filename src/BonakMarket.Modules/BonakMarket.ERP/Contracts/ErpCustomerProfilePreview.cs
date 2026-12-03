#nullable enable

namespace BonakMarket.ERP.Contracts;

/// <summary>Read-only, time-bound proposal for a linked customer; never a customer update request.</summary>
public sealed record ErpCustomerProfilePreview(
    int CustomerId,
    string CompanyCode,
    string SourceCode,
    string ExternalId,
    Guid MappingRevision,
    DateTime RetrievedUtc,
    bool ProfileIncomplete,
    int? SuggestedGuildId,
    IReadOnlyList<ErpProfileField> Fields);
