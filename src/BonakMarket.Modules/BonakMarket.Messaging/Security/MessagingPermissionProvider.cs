using BonakMarket.Core.Identity;
using BonakMarket.Core.Security;

namespace BonakMarket.Messaging.Security;

public sealed class MessagingPermissionProvider : IPermissionProvider
{
    public IEnumerable<PermissionRecord> GetPermissions() =>
        PermissionHelper.GetPermissions(typeof(MessagingPermissions))
            .Select(x => new PermissionRecord { SystemName = x });

    public IEnumerable<DefaultPermissionRecord> GetDefaultPermissions()
    {
        yield return new DefaultPermissionRecord
        {
            CustomerRoleSystemName = SystemCustomerRoleNames.Administrators,
            PermissionRecords = new[] { new PermissionRecord { SystemName = MessagingPermissions.Self } }
        };
    }
}
