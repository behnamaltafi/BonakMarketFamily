namespace BonakMarket.Messaging.Security;

/// <summary>Tenant-wide messaging administration privileges.</summary>
public static class MessagingPermissions
{
    public const string Self = "messaging";
    public const string Read = "messaging.read";
    public const string Retry = "messaging.retry";
    public const string Cancel = "messaging.cancel";
    public const string Configure = "messaging.configure";
}
