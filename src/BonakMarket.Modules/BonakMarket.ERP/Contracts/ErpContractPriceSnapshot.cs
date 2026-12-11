#nullable enable

namespace BonakMarket.ERP.Contracts;

/// <summary>Compact source rate; other scope dimensions are not silently treated as universal.</summary>
internal sealed record ErpContractRate(string Id, string? CustomerId, bool OtherScopes,
    DateOnly? From, DateOnly? Through, decimal? RialAmount);

/// <summary>Product-level local rate snapshot, isolated from the public product price.</summary>
internal sealed record ErpContractPriceSnapshot(int MappingId, int ProductId, string ExternalId,
    Guid ConfigurationVersion, Guid RouteRevision, DateTime FetchedUtc, IReadOnlyList<ErpContractRate> Rates);
