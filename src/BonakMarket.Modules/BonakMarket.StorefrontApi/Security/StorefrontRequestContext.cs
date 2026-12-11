using BonakMarket.Core.Identity;

namespace BonakMarket.StorefrontApi.Security;

public sealed class StorefrontRequestContext
{
    public Customer Customer { get; internal set; }
    public int StoreId { get; internal set; }
    public bool IsGuestCart { get; internal set; }
}
