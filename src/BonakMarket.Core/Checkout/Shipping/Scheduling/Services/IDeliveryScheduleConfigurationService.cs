#nullable enable

using System.Threading;

namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Validates and changes calendar policy as a single transaction with slot reconciliation.</summary>
public interface IDeliveryScheduleConfigurationService
{
    /// <summary>Loads the existing policy, if any, for the native method and store.</summary>
    Task<DeliveryScheduleConfiguration?> GetAsync(int storeId, int shippingMethodId, CancellationToken cancellationToken = default);

    /// <summary>Saves a complete configuration. Returns false when the expected version is stale.</summary>
    Task<bool> SaveAsync(DeliveryScheduleConfiguration configuration, CancellationToken cancellationToken = default);
}
