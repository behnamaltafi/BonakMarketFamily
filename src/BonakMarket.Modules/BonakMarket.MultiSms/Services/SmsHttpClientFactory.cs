using System.Net.Http;

namespace BonakMarket.MultiSms.Services;

/// <summary>Creates independent, non-redirecting clients without automatic factory request logging.</summary>
internal static class SmsHttpClientFactory
{
    internal static HttpClient Create()
        => new(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AllowAutoRedirect = false
        })
        {
            Timeout = TimeSpan.FromSeconds(12)
        };
}
