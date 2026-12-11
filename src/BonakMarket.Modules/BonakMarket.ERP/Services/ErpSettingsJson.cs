using System.Text.Json;
using System.Text.Json.Serialization;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Services;
public static class ErpSettingsJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true
    };
    public static T Read<T>(string json) where T : class, new()
    {
        try { return string.IsNullOrWhiteSpace(json) ? new T() : JsonSerializer.Deserialize<T>(json, Options)
            ?? throw new ErpIntegrationException("invalid_settings"); }
        catch (JsonException) { throw new ErpIntegrationException("invalid_settings"); }
    }
    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);

    // Preserve the saved version unless the serialized provider policy has changed.
    internal static void ApplyProviderSettings<T>(ErpConnection connection, string before, T value)
    {
        var after = Write(value);
        if (before != after)
        {
            connection.ProviderSettingsJson = after;
            connection.ConfigurationVersion = Guid.NewGuid();
        }
    }
}
