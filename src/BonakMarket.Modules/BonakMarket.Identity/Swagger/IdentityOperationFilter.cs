using System.Text.Json;
using BonakMarket.Identity.CustomerApi;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace BonakMarket.Identity.Swagger;

/// <summary>Documents the actual customer authentication boundary, not MVC AllowAnonymous metadata.</summary>
internal sealed class IdentityOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var path = context.ApiDescription.RelativePath;
        if (context.ApiDescription.GroupName != IdentitySwaggerConfiguration.DocumentName ||
            !IdentitySwaggerConfiguration.IsIdentityPath(path)) return;

        var route = path.Substring("api/identity/v1/".Length).TrimEnd('/').ToLowerInvariant();
        var method = context.ApiDescription.HttpMethod;
        var sms = route.StartsWith("auth/sms/");
        var logout = route == "auth/logout";
        var refresh = route == "auth/refresh";
        var privateAccount = route.StartsWith("me/");

        operation.Tags = new List<OpenApiTag> { new() { Name =
            sms ? "Authentication" :
            route.StartsWith("me/security/") ? "Account Security" :
            route.StartsWith("me/addresses") ? "Addresses" :
            route == "guilds" ? "Guilds" :
            route.StartsWith("locations/") ? "Locations" :
            route.StartsWith("me/") ? "Profile" : "Authentication" } };
        operation.OperationId = "Identity_" + method + "_" + route.Replace('/', '_');
        operation.Security = new List<OpenApiSecurityRequirement>();
        foreach (var parameter in operation.Parameters.Where(x => x.In == ParameterLocation.Query))
        {
            parameter.Name = JsonNamingPolicy.CamelCase.ConvertName(parameter.Name);
        }
        if (privateAccount || logout)
        {
            operation.Security.Add(Requirement("Bearer"));
            if (logout) operation.Security.Add(new OpenApiSecurityRequirement());
            AddResponse(operation, "401", "Missing, invalid, expired or revoked credential.");
        }

        if (sms)
        {
            operation.Description = (operation.Description ?? "") + " Token-only JSON for web and mobile. HTTPS required by default. No cookie or CSRF token required.";
            AddResponse(operation, "400", "Invalid phone, challenge, OTP or HTTPS requirement.");
            AddResponse(operation, "404", "SMS login is disabled.");
            AddResponse(operation, "429", "OTP quota or verification limit; honor Retry-After and retryAfter when supplied.");
            AddResponse(operation, "503", "Customer token issuance unavailable.");
        }
        else if (logout)
        {
            operation.Description = "Send a valid Bearer access token with no body, OR omit Authorization and send the current refreshToken in the JSON body. Never send both. Revokes only the current API session; MVC cookies are unaffected.";
        }
        else if (refresh)
        {
            operation.Description = (operation.Description ?? "") +
                " Supply the refresh credential in the request body. No access token or cookie CSRF token is required. Replace both tokens after a successful rotation.";
            AddResponse(operation, "401", "Invalid, expired, revoked or reused refresh credential, or token issuance disabled.");
        }
        else if (privateAccount)
        {
            AddResponse(operation, "400", "Invalid request or HTTPS requirement.");
            if (route.StartsWith("me/security/"))
                AddResponse(operation, "404", "Phone profile or SMS login capability disabled.");
            if (route.StartsWith("me/addresses"))
            {
                AddResponse(operation, "404", "Address not found or not owned by current customer.");
                if (method != "GET")
                {
                    AddResponse(operation, "409", "Address conflict.");
                    AddResponse(operation, "422", "Address validation failed.");
                }
                if ((route, method) is ("me/addresses", "POST") or ("me/addresses/{id}", "PUT"))
                {
                    operation.Responses["409"].Description += " Field errors may include iran_not_configured or address_shared.";
                    operation.Responses["422"].Description += " Field errors include required, invalid_province, invalid_city, invalid_coordinates and country_not_allowed.";
                }
            }
            if (route == "me/profile" && method == "PUT")
                AddResponse(operation, "422", "Profile validation failed. Field errors include account_ineligible, guild_required, guild_invalid, invalid_national_code, field_too_long, username_conflict and username_must_match_verified_phone.");
        }
        if (route == "me/addresses/settings")
            AddResponse(operation, "409", "Address country configuration is missing.");
        if (operation.RequestBody != null)
        {
            operation.RequestBody.Required = !logout;
            AddResponse(operation, "415", "Unsupported request content type.");
        }

        if (!operation.Responses.ContainsKey("400"))
            AddResponse(operation, "400", "Invalid request.");
        AddResponse(operation, "500", "Unexpected server error. Use traceId for support.");
        foreach (var entry in operation.Responses)
        {
            if (!int.TryParse(entry.Key, out var status) || status < 400 || status >= 600) continue;
            var codes = KnownCodes(route, method, status);
            var values = new OpenApiArray();
            foreach (string code in codes)
                values.Add(new OpenApiString(code));
            entry.Value.Extensions["x-error-codes"] = values;
            entry.Value.Description += " Known codes: " + string.Join(", ", codes) + ".";
            if (status == 429 && route == "auth/sms/request")
            {
                entry.Value.Headers["Retry-After"] = new OpenApiHeader
                {
                    Description = "Optional number of seconds before retrying.",
                    Schema = new OpenApiSchema { Type = "integer", Minimum = 0 }
                };
            }
            entry.Value.Content ??= new Dictionary<string, OpenApiMediaType>();
            entry.Value.Content.Clear();
            entry.Value.Content["application/problem+json"] = new OpenApiMediaType
            {
                Schema = new OpenApiSchema
                {
                    Type = "object",
                    Required = new HashSet<string> { "status", "code", "title", "traceId" },
                    AdditionalPropertiesAllowed = true,
                    Properties = new Dictionary<string, OpenApiSchema>
                    {
                        ["status"] = new() { Type = "integer", Format = "int32" },
                        ["code"] = new() { Type = "string", Description = "Stable machine-readable error code." },
                        ["title"] = new() { Type = "string" },
                        ["detail"] = new() { Type = "string", Nullable = true },
                        ["traceId"] = new() { Type = "string" },
                        ["retryAfter"] = new() { Type = "integer", Format = "int32", Description = "Optional seconds until retry." },
                        ["errors"] = new() { Type = "object", AdditionalProperties = new OpenApiSchema
                            { Type = "array", Items = new OpenApiSchema { Type = "string" } } },
                        ["warnings"] = new() { Type = "array", Items = new OpenApiSchema { Type = "string" } }
                    }
                }
            };
            CustomerErrorDocumentation.Describe(entry.Value.Content["application/problem+json"].Schema);
        }
    }

    private static string[] KnownCodes(string route, string method, int status)
    {
        if (status == 400)
        {
            var codes = new List<string> { "invalid_request", "validation_failed" };
            if (route.StartsWith("auth/") || route.StartsWith("me/"))
                codes.Add("https_required");
            switch (route)
            {
                case "auth/sms/request":
                    codes.Add("invalid_phone");
                    break;
                case "auth/sms/verify":
                    codes.AddRange(["invalid_code", "otp_expired"]);
                    break;
                case "auth/logout":
                    codes.Add("ambiguous_logout_credentials");
                    break;
                case "me/security/phone/reauth/request":
                    codes.Add("reauth_unavailable");
                    break;
                case "me/security/phone/request":
                    codes.Add("reauth_required_or_phone_unavailable");
                    break;
                case "me/security/phone/reauth/verify":
                case "me/security/phone/verify":
                    codes.Add("invalid_code");
                    break;
            }
            return codes.ToArray();
        }

        return status switch
        {
            401 when route == "auth/refresh" => ["invalid_refresh_token"],
            401 when route == "auth/logout" => ["authentication_required", "invalid_access_token", "invalid_refresh_token"],
            401 => ["authentication_required", "invalid_access_token"],
            404 when route.StartsWith("auth/sms/") => ["sms_login_disabled"],
            404 when route.StartsWith("me/addresses") => ["address_not_found"],
            404 => ["not_found"],
            409 when route == "me/addresses/settings" => ["iran_not_configured"],
            409 when (route, method) is ("me/addresses", "POST") or ("me/addresses/{id}", "PUT") => ["validation_failed"],
            409 => ["conflict"],
            422 => ["validation_failed"],
            429 when route == "auth/sms/request" => ["otp_resend_too_soon", "otp_daily_limit", "otp_request_conflict"],
            429 => ["otp_attempt_limit"],
            500 => ["internal_error"],
            503 => ["mobile_tokens_unavailable"],
            _ => ["request_failed"]
        };
    }

    private static OpenApiSecurityRequirement Requirement(string scheme) => new()
    {
        [new OpenApiSecurityScheme { Reference = new OpenApiReference
            { Type = ReferenceType.SecurityScheme, Id = scheme } }] = Array.Empty<string>()
    };

    private static void AddResponse(OpenApiOperation operation, string code, string description)
    {
        if (operation.Responses.TryGetValue(code, out var existing))
            existing.Description = description;
        else
            operation.Responses.Add(code, new OpenApiResponse { Description = description });
    }

}
