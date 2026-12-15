namespace BonakMarket.Core.Messaging;

/// <summary>The scoped preference is ambiguous or could not be updated safely.</summary>
public sealed class CustomerNotificationPreferenceConflictException : Exception
{
    public CustomerNotificationPreferenceConflictException()
        : base("Customer notification preference conflict.")
    {
    }
}
