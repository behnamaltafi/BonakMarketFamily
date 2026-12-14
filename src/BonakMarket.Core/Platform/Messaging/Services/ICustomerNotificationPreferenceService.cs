#nullable enable
using BonakMarket.Core.Identity;

namespace BonakMarket.Core.Messaging;

/// <summary>Manages an eligible customer's notification preferences for an explicit store.</summary>
public interface ICustomerNotificationPreferenceService
{
    /// <summary>Reads the order in-app preference; null indicates an inaccessible customer or store.</summary>
    Task<CustomerNotificationPreference?> GetOrderStatusAsync(Customer customer, int storeId, CancellationToken ct = default);

    /// <summary>Replaces the order in-app preference without modifying existing notification history.</summary>
    Task<CustomerNotificationPreference?> SetOrderStatusAsync(Customer customer, int storeId, bool enabled, CancellationToken ct = default);

    /// <summary>Reads the independent transactional order SMS preference.</summary>
    Task<CustomerNotificationPreference?> GetOrderSmsAsync(Customer customer, int storeId, CancellationToken ct = default);

    /// <summary>Replaces the order SMS preference; does not enroll the customer in marketing.</summary>
    Task<CustomerNotificationPreference?> SetOrderSmsAsync(Customer customer, int storeId, bool enabled, CancellationToken ct = default);
}
