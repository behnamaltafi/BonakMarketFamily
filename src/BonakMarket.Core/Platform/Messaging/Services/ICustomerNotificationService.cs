#nullable enable
using BonakMarket.Core.Identity;

namespace BonakMarket.Core.Messaging;

/// <summary>Reads and acknowledges private customer notifications in an explicit customer/store scope.</summary>
public interface ICustomerNotificationService
{
    /// <summary>Read-only, uncached notifications ordered newest first, with optional read-state filter.</summary>
    IQueryable<CustomerNotification> Query(Customer customer, int storeId, bool? isRead = null);

    /// <summary>Counts visible unread notifications without materializing them.</summary>
    Task<int> UnreadCountAsync(Customer customer, int storeId, CancellationToken ct = default);

    /// <summary>Marks an owned notification read once; returns false for a missing or inaccessible notification.</summary>
    Task<bool> MarkReadAsync(Customer customer, int storeId, int id, CancellationToken ct = default);

    /// <summary>Marks currently visible unread notifications read in one database statement.</summary>
    Task MarkAllReadAsync(Customer customer, int storeId, CancellationToken ct = default);
}
