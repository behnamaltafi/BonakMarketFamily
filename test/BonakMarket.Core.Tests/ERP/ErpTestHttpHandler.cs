using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace BonakMarket.Core.Tests.ERP;

internal sealed class ErpTestHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
{
    internal List<Uri> Requests { get; } = new();
    internal List<HttpMethod> Methods { get; } = new();
    internal List<string> Bodies { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);
        Methods.Add(request.Method);
        Bodies.Add(request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken));
        return reply(request);
    }
}
