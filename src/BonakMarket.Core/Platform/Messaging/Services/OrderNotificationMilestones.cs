namespace BonakMarket.Core.Messaging;

internal static class OrderNotificationMilestones
{
    // One notification per milestone per order. A later repeat does not create another.
    internal static IEnumerable<CustomerNotificationKind> Detect(OrderNotificationState current, OrderNotificationState previous)
    {
        if (previous == null)
        {
            // Native placement inserts a pending order, including immediately paid orders.
            if (!current.IsPending)
            {
                yield break;
            }

            yield return CustomerNotificationKind.OrderPlaced;
            if (current.IsPaid && current.OrderTotal > 0m)
            {
                yield return CustomerNotificationKind.PaymentConfirmed;
            }

            yield break;
        }

        if (current.IsPaid && !previous.IsPaid && current.OrderTotal > 0m)
        {
            yield return CustomerNotificationKind.PaymentConfirmed;
        }

        if (current.IsShipped && !previous.IsShipped && !previous.IsDelivered)
        {
            yield return CustomerNotificationKind.OrderShipped;
        }

        if (current.IsDelivered && !previous.IsDelivered)
        {
            yield return CustomerNotificationKind.OrderDelivered;
        }

        if (current.IsCancelled && !previous.IsCancelled)
        {
            yield return CustomerNotificationKind.OrderCancelled;
        }
    }
}
