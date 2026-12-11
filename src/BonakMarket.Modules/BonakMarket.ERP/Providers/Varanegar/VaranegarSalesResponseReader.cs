using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Services;

namespace BonakMarket.ERP.Providers.Varanegar;

/// <summary>Interprets bounded Varanegar sales responses without submitting or authorizing a command.</summary>
internal static class VaranegarSalesResponseReader
{
    private static readonly JsonSerializerOptions ReadJson = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    internal static ErpSalesWriteResult ReadWriteResult(JsonElement root, bool expectDocuments)
    {
        var rows = ReadRows<VaranegarSalesWriteMessage>(root);
        if (rows.Count == 0 || rows.Any(x => x.MessageType != 0 || (x.ResultCode.HasValue && x.ResultCode != 0)))
            return new(false, Array.Empty<ErpSalesWriteDocument>(), "sales_response_requires_review");

        var documents = new List<ErpSalesWriteDocument>();
        if (expectDocuments)
        {
            foreach (var row in rows)
            {
                var number = StringValue(row.ExtraInfo1);
                var idText = StringValue(row.ExtraInfo2);
                var type = StringValue(row.ExtraInfo3);
                if (string.IsNullOrWhiteSpace(number) || number.Length > 100 || number.Any(char.IsControl) ||
                    !int.TryParse(idText, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0 ||
                    string.IsNullOrWhiteSpace(type) || type.Length > 100 || type.Any(char.IsControl))
                    return new(false, Array.Empty<ErpSalesWriteDocument>(), "sales_response_requires_review");
                documents.Add(new ErpSalesWriteDocument(id, number, type));
            }
        }
        return new(true, documents, null);
    }

    private static string StringValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.GetRawText(),
        _ => null
    };

    internal static IReadOnlyList<T> ReadRows<T>(JsonElement root) where T : class
    {
        try
        {
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("value", out var value))
                root = value;
            if (root.ValueKind == JsonValueKind.Object)
                return new[] { root.Deserialize<T>(ReadJson) ?? throw new JsonException() };
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() > 10000)
                throw new JsonException();
            return root.EnumerateArray().Select(x => x.Deserialize<T>(ReadJson) ?? throw new JsonException()).ToArray();
        }
        catch (JsonException)
        {
            throw new ErpIntegrationException("invalid_sales_response");
        }
    }
}
