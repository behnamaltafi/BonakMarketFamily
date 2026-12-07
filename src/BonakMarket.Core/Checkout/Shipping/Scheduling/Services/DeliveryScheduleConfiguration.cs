#nullable enable

namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Complete versioned policy configuration for a native store/shipping method pair.</summary>
public sealed record DeliveryScheduleConfiguration(int StoreId, int ShippingMethodId, int Version,
    bool IsActive, bool IsSelectionRequired, int MinimumLeadTimeMinutes, int MaxBookingDays,
    int ReservationTimeoutMinutes, string TimeZoneId, IReadOnlyList<DeliveryWeeklyWindow> WeeklyRules,
    IReadOnlyList<DeliveryDateWindow> Exceptions);
