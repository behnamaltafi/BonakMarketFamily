using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Mvc;
using BonakMarket.Json;

namespace BonakMarket.StorefrontApi.Serialization;

internal static class StorefrontJsonOptions
{
    internal static JsonOptions CreateRequestOptions(JsonOptions native)
    {
        var options = new JsonOptions
        {
            AllowInputFormatterExceptionMessages = native.AllowInputFormatterExceptionMessages
        };
        options.JsonSerializerOptions.ApplyFrom(native.JsonSerializerOptions);
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
        return options;
    }

    internal static JsonSerializerOptions CreateResponseOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver()
        };

        // All Storefront DateTime DTO values are UTC instants (including checkout expiry).
        // SQL Server may materialize UTC timestamps with an unspecified DateTimeKind.
        options.Converters.Add(new UtcDateTimeConverter());
        options.Converters.Add(new UtcDateTimeOffsetConverter());
        return options;
    }
}
