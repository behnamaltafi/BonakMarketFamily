using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Formatters;

namespace BonakMarket.StorefrontApi.Controllers;

/// <summary>Applies the customer JSON contract without changing native MVC or OData formatters.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
internal sealed class StorefrontJsonResponseAttribute : Attribute, IAlwaysRunResultFilter
{
    private static readonly SystemTextJsonOutputFormatter Formatter = new(CreateOptions());

    internal static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        // All Storefront DateTime DTO values are UTC instants (including checkout expiry).
        // SQL Server may materialize UTC timestamps with an unspecified DateTimeKind.
        options.Converters.Add(new UtcDateTimeConverter());
        options.Converters.Add(new UtcDateTimeOffsetConverter());
        return options;
    }

    public void OnResultExecuting(ResultExecutingContext context)
    {
        // Identity owns ProblemDetails normalization; file and empty responses are not JSON DTOs.
        if (context.Result is not ObjectResult result ||
            result.Value is ProblemDetails || result.StatusCode is >= 400)
            return;

        result.Formatters.Clear();
        result.Formatters.Add(Formatter);
        result.ContentTypes.Clear();
        result.ContentTypes.Add("application/json");
    }

    public void OnResultExecuted(ResultExecutedContext context) { }

    private sealed class UtcDateTimeConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => AsUtc(reader.GetDateTime());

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
            => writer.WriteStringValue(AsUtc(value));

        private static DateTime AsUtc(DateTime value) => value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime();
    }

    private sealed class UtcDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.GetDateTimeOffset().ToUniversalTime();

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.ToUniversalTime());
    }
}
