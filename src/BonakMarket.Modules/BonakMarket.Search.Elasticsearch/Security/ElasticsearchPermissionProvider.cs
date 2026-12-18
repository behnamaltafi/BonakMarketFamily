using System.Collections.Generic;
using System.Linq;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Security;

namespace BonakMarket.Search.Elasticsearch.Security;

/// <summary>Native permission declarations for search administration.</summary>
public sealed class ElasticsearchPermissionProvider : IPermissionProvider
{
    public IEnumerable<PermissionRecord> GetPermissions() =>
        PermissionHelper.GetPermissions(typeof(ElasticsearchPermissions))
            .Select(x => new PermissionRecord { SystemName = x });

    public IEnumerable<DefaultPermissionRecord> GetDefaultPermissions()
    {
        yield return new DefaultPermissionRecord
        {
            CustomerRoleSystemName = SystemCustomerRoleNames.Administrators,
            PermissionRecords = new[] { new PermissionRecord { SystemName = ElasticsearchPermissions.Self } }
        };
    }
}
