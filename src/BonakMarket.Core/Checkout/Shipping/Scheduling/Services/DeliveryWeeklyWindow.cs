namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Editable weekly delivery window expressed in local minutes.</summary>
public sealed record DeliveryWeeklyWindow(DayOfWeek DayOfWeek, int StartMinute, int EndMinute, int Capacity);
