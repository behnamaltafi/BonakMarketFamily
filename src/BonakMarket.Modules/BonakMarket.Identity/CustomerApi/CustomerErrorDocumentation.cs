using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;

namespace BonakMarket.Identity.CustomerApi;

/// <summary>Describes the canonical customer error contract in each module's OpenAPI document.</summary>
internal static class CustomerErrorDocumentation
{
    internal static void AddCatalog(OpenApiDocument document)
    {
        var catalog = new OpenApiObject();
        foreach (string code in CustomerErrorMessages.Codes)
        {
            catalog[code] = new OpenApiObject
            {
                ["en"] = new OpenApiString(CustomerErrorMessages.Get(code, false)),
                ["fa"] = new OpenApiString(CustomerErrorMessages.Get(code, true))
            };
        }

        document.Extensions["x-error-catalog"] = catalog;
        document.Info.Description += " Send Accept-Language: fa or en for localized errors (Persian by default). " +
            "Use code for decisions, message for display and fieldErrors for forms. " +
            "The root x-error-catalog maps each known code to en and fa messages. " +
            "See x-error-codes on individual responses and allow for new codes.";
    }

    internal static void Describe(OpenApiSchema problem)
    {
        problem.Required.Add("message");
        problem.Properties["title"].Description = "ProblemDetails title; always identical to code.";
        problem.Properties["message"] = new OpenApiSchema
        {
            Type = "string",
            Description = "Display text selected by Accept-Language (fa or en), defaulting to Persian."
        };
        problem.Properties["fieldErrors"] = new OpenApiSchema
        {
            Type = "array",
            Description = "Field-specific validation issues. Use this array instead of the removed legacy errors dictionary.",
            Items = new OpenApiSchema
            {
                Type = "object",
                Required = new HashSet<string> { "field", "code", "message" },
                Properties = new Dictionary<string, OpenApiSchema>
                {
                    ["field"] = new() { Type = "string", Description = "Request field path with optional array indices, or $ for a form-wide error." },
                    ["code"] = new() { Type = "string", Description = "Stable validation code." },
                    ["message"] = new() { Type = "string", Description = "Localized field message." }
                }
            }
        };
    }
}
