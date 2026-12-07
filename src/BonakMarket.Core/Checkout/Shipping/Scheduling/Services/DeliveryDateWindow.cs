namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Editable local-date closure or replacement window.</summary>
public sealed record DeliveryDateWindow(DateOnly Date, bool IsClosed, int StartMinute, int EndMinute, int Capacity);
