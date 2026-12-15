using BonakMarket.ERP.Services;

namespace BonakMarket.ERP.Authentication;
public sealed class ErpAuthenticationResolver(IEnumerable<IErpAuthenticator> authenticators)
{
    public string[] Names => authenticators.Select(x => x.SystemName).ToArray();
    public IErpAuthenticator Resolve(string name) => authenticators.SingleOrDefault(
        x => string.Equals(x.SystemName, name, StringComparison.OrdinalIgnoreCase))
        ?? throw new ErpIntegrationException("unsupported_authentication");
}
