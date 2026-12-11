namespace BonakMarket.ERP.Authentication;

public sealed class NoAuthentication : IErpAuthenticator
{
    public string SystemName => "None";
    public string DefaultSettingsJson => "{}";
    public void Validate(BonakMarket.ERP.Domain.ErpConnection connection) { }
    public Task AuthenticateAsync(BonakMarket.ERP.Domain.ErpConnection connection, System.Net.Http.HttpRequestMessage request, CancellationToken ct)
        => Task.CompletedTask;
    public Task InvalidateAsync(BonakMarket.ERP.Domain.ErpConnection connection, System.Net.Http.HttpRequestMessage rejectedRequest, CancellationToken ct) => Task.CompletedTask;
}
