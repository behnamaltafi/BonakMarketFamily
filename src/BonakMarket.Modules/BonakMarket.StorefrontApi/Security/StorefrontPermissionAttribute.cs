namespace BonakMarket.StorefrontApi.Security;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class StorefrontPermissionAttribute(string permission) : Attribute
{
    public string Permission { get; } = permission;
}
