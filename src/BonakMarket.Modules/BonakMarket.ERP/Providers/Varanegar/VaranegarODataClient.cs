using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;
using BonakMarket.ERP.Services;

namespace BonakMarket.ERP.Providers.Varanegar;
public sealed class VaranegarODataClient(ErpHttpClient http, ErpEndpointPolicy endpoints)
{
    private static readonly JsonSerializerOptions Json = new()
    { PropertyNameCaseInsensitive = true, NumberHandling = JsonNumberHandling.AllowReadingFromString };

    public Task<List<T>> ReadAsync<T>(ErpConnection c, string entity, int skip, int take, CancellationToken ct)
        => ReadAsync<T>(c, entity, skip, take, "Id", null, ct);

    // Customer queries use CustId and a provider-built, validated filter.
    internal async Task<List<T>> ReadAsync<T>(ErpConnection c, string entity, int skip, int take, string orderBy, string filter, CancellationToken ct, bool requireSamePath = false)
    {
        if (!c.Enabled) throw new ErpIntegrationException("connection_disabled");
        if (skip < 0 || take is < 1 or > 100 || c.TimeoutSeconds is < 1 or > 120)
            throw new ErpIntegrationException("invalid_page_or_timeout");
        var root = endpoints.ValidateBase(c.BaseUrl);
        var prefix = ErpSettingsJson.Read<VaranegarSettings>(c.ProviderSettingsJson).ODataPrefix?.Trim('/');
        var endpoint = endpoints.Relative(root, string.IsNullOrEmpty(prefix) ? entity : prefix + "/" + entity.TrimStart('/'));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(c.TimeoutSeconds));
        var token = timeout.Token;
        try
        {
            var query = "$orderby=" + orderBy + "&$skip=" + skip.ToString(CultureInfo.InvariantCulture) + "&$top=" + take.ToString(CultureInfo.InvariantCulture);
            if (filter != null) query += "&$filter=" + Uri.EscapeDataString(filter);
            Uri next = new UriBuilder(endpoint) { Query = query }.Uri;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var rows = new List<T>();
            while (next != null)
            {
                if (!seen.Add(next.AbsoluteUri) || seen.Count > 100) throw new ErpIntegrationException("pagination_loop");
                using var doc = await http.GetAsync(c, next, token);
                var envelope = doc.RootElement;
                AppendRows(envelope, rows, take);
                next = ReadNextLink(envelope, root, endpoint, next, rows.Count < take, requireSamePath || orderBy == "CustId");
            }
            return rows;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new ErpIntegrationException("timeout"); }
        catch (JsonException) { throw new ErpIntegrationException("invalid_json"); }
        catch (FormatException) { throw new ErpIntegrationException("invalid_response_format"); }
    }

    private static void AppendRows<T>(JsonElement envelope, List<T> rows, int take)
    {
        JsonElement values;
        if (envelope.ValueKind == JsonValueKind.Array) values = envelope;
        else if (envelope.ValueKind == JsonValueKind.Object && envelope.TryGetProperty("value", out var list) && list.ValueKind == JsonValueKind.Array) values = list;
        else throw new ErpIntegrationException("unexpected_odata_envelope");
        foreach (var row in values.EnumerateArray())
        {
            if (rows.Count == take) throw new ErpIntegrationException("page_limit_exceeded");
            rows.Add(row.Deserialize<T>(Json) ?? throw new ErpIntegrationException("invalid_row"));
        }
    }

    private Uri ReadNextLink(JsonElement envelope, Uri root, Uri endpoint, Uri previous, bool hasRemainingCapacity, bool requireSamePath)
    {
        if (envelope.ValueKind == JsonValueKind.Object &&
            (envelope.TryGetProperty("@odata.nextLink", out var link) || envelope.TryGetProperty("odata.nextLink", out link)) &&
            link.ValueKind != JsonValueKind.Null)
        {
            if (link.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(link.GetString()))
                throw new ErpIntegrationException("invalid_next_link");
            if (hasRemainingCapacity)
            {
                var next = endpoints.SameOrigin(root, new Uri(previous, link.GetString()));
                if (requireSamePath && next.AbsolutePath != endpoint.AbsolutePath)
                    throw new ErpIntegrationException("unexpected_destination");
                return next;
            }
        }
        return null;
    }
}
