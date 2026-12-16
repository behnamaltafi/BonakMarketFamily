using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using BonakMarket.Identity.Models;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace BonakMarket.Identity.Swagger;

/// <summary>Describes Identity JSON camelCase property names and optional profile and address data.</summary>
internal sealed class IdentitySchemaFilter : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        var type = context.Type;
        if (type.Namespace != typeof(IdentityTokenResponse).Namespace || schema.Properties == null)
            return;

        bool request = type.Name.EndsWith("Request", StringComparison.Ordinal);
        bool address = type == typeof(AddressUpdateRequest);
        if (address)
        {
            schema.Description = "See GET /api/identity/v1/me/addresses/settings for additional store-specific required fields. " +
                "Supply a published city ID in the selected province or a matching city name. An update may retain the existing city in the same province. " +
                "When setting or clearing coordinates, send both latitude and longitude.";
        }

        var nullability = new NullabilityInfoContext();
        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            string key = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ??
                JsonNamingPolicy.CamelCase.ConvertName(property.Name);
            string name = schema.Properties.Keys.FirstOrDefault(x =>
                string.Equals(x, property.Name, StringComparison.OrdinalIgnoreCase) || x == key);
            if (name == null)
                continue;

            var value = schema.Properties[name];
            if (name != key)
            {
                schema.Properties.Remove(name);
                schema.Properties.Add(key, value);
                if (schema.Required.Remove(name))
                    schema.Required.Add(key);
                name = key;
            }
            var state = nullability.Create(property).ReadState;
            // CustomerAddressService.SaveAsync enforces these fields independently of store settings.
            if (address && property.Name is nameof(AddressUpdateRequest.FirstName) or nameof(AddressUpdateRequest.LastName))
            {
                schema.Required.Add(name);
                value.MinLength = 1;
                value.Nullable = false;
            }
            else if (address && property.Name == nameof(AddressUpdateRequest.StateProvinceId))
            {
                schema.Required.Add(name);
                value.Minimum = 1;
                value.Nullable = false;
            }
            else if (!request && state == NullabilityState.NotNull)
            {
                schema.Required.Add(name);
                value.Nullable = false;
            }
            else if (state == NullabilityState.Nullable && !schema.Required.Contains(name))
            {
                if (value.Reference == null)
                {
                    value.Nullable = true;
                }
                else
                {
                    // A nullable sibling of $ref is ignored in OpenAPI 3.0.
                    schema.Properties[name] = new OpenApiSchema
                    {
                        OneOf = [value, new OpenApiSchema { Type = "object", Nullable = true, Enum = [new OpenApiNull()] }]
                    };
                }
            }
        }
    }
}
