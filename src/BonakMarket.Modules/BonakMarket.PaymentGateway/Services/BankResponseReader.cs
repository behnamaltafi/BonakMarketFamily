using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Reads bounded bank responses without interpreting payment outcomes.</summary>
internal static class BankResponseReader
{
    internal const int MaxBodyBytes = 65536;

    internal static async Task<byte[]> ReadBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var body = await response.Content.ReadAsByteArrayAsync(ct);
        return body.Length is > 0 and <= MaxBodyBytes ? body : null;
    }

    internal static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var body = await ReadBodyAsync(response, ct);
        return body == null ? null : JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 16 });
    }
}
