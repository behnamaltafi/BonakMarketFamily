#nullable enable

namespace BonakMarket.ERP.Contracts;

/// <summary>Approved request date and immutable routing version for a queued native order.</summary>
public sealed record ErpQueuedOrderDispatch(DateOnly OrderDate, int ConnectionId, Guid ConfigurationVersion, Guid RouteRevision);
