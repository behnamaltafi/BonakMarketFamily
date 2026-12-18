using System.Net.Http;

namespace BonakMarket.Core.Tests.ERP;

internal sealed class ErpTestHttpFactory(ErpTestHttpHandler handler) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
}
