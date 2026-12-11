namespace BonakMarket.ERP.Services;

public sealed class ErpIntegrationException(string code) : Exception(code)
{
    public string Code { get; } = code;
}
