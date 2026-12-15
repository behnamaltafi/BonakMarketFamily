namespace BonakMarket.Core.Messaging;

internal static class CustomerNotificationPolicy
{
    private static readonly CustomerNotificationKind[] Kinds = Enum.GetValues<CustomerNotificationKind>();

    internal static bool Allows(CustomerNotificationSettings global, CustomerNotificationSettings store,
        CustomerNotificationKind kind)
        => global.Enabled && store.Enabled && AllowsKind(global, kind) && AllowsKind(store, kind);

    internal static bool AllowsAny(CustomerNotificationSettings global, CustomerNotificationSettings store)
    {
        foreach (var kind in Kinds)
        {
            if (Allows(global, store, kind))
            {
                return true;
            }
        }

        return false;
    }

    private static bool AllowsKind(CustomerNotificationSettings settings, CustomerNotificationKind kind) => kind switch
    {
        CustomerNotificationKind.OrderPlaced => settings.OrderPlaced,
        CustomerNotificationKind.PaymentConfirmed => settings.PaymentConfirmed,
        CustomerNotificationKind.OrderShipped => settings.OrderShipped,
        CustomerNotificationKind.OrderDelivered => settings.OrderDelivered,
        CustomerNotificationKind.OrderCancelled => settings.OrderCancelled,
        _ => false
    };
}
