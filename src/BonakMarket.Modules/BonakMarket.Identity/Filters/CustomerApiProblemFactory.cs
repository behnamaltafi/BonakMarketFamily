using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using BonakMarket.Identity.CustomerApi;
using BonakMarket.Identity.Models;

namespace BonakMarket.Identity.Filters;

/// <summary>Shared error contract for MVC results and the customer exception handler.</summary>
internal static class CustomerApiProblemFactory
{
    internal const string ContentType = CustomerProblemResponse.ContentType;

    internal static PathString GetOriginalPath(HttpContext http)
    {
        var exception = http.Features.Get<IExceptionHandlerPathFeature>();
        if (exception != null)
        {
            return new PathString(exception.Path);
        }

        var status = http.Features.Get<IStatusCodeReExecuteFeature>();
        return status == null ? http.Request.Path : new PathString(status.OriginalPath);
    }

    internal static string GetTraceId(HttpContext http)
        => CustomerProblemResponse.GetTraceId(http);

    internal static ProblemDetails Unexpected(HttpContext http)
        => Create(http, StatusCodes.Status500InternalServerError, "internal_error");

    internal static IActionResult Normalize(IActionResult result, HttpContext http)
    {
        // A fallback /Error result must never serialize ErrorModel or exception data.
        if (http.Features.Get<IExceptionHandlerPathFeature>() != null)
        {
            return ToResult(Unexpected(http));
        }

        var reExecute = http.Features.Get<IStatusCodeReExecuteFeature>();
        var value = (result as ObjectResult)?.Value;
        var status = reExecute?.OriginalStatusCode ?? (result as IStatusCodeActionResult)?.StatusCode ?? (value as ProblemDetails)?.Status;
        if (status is not (>= 400 and < 600))
        {
            return result;
        }

        var problem = reExecute == null ? value as ProblemDetails ?? new ProblemDetails() : new ProblemDetails();
        var explicitCode = (value as IdentityCodeResponse)?.Code ?? (value as OtpErrorResponse)?.Code;
        if (value is OtpErrorResponse { RetryAfter: int retryAfter })
        {
            problem.Extensions["retryAfter"] = retryAfter;
        }

        // Preserve existing stable business codes rather than free-text server errors.
        if (!IsStableCode(explicitCode) && problem.Extensions.TryGetValue("code", out var extensionCode) && extensionCode is string codeValue && IsStableCode(codeValue))
        {
            explicitCode = codeValue;
        }

        if (!IsStableCode(explicitCode) && IsStableCode(problem.Title))
        {
            explicitCode = problem.Title;
        }

        var path = GetOriginalPath(http);
        var code = IsStableCode(explicitCode) ? explicitCode : status switch
        {
            400 when problem is ValidationProblemDetails => "validation_failed",
            400 => "invalid_request",
            401 when path.StartsWithSegments("/api/identity/v1/auth/refresh") => "invalid_refresh_token",
            401 when http.Request.Headers.ContainsKey("Authorization") => "invalid_access_token",
            401 => "authentication_required",
            403 => "permission_denied",
            404 when path.StartsWithSegments("/api/identity/v1/me/addresses") => "address_not_found",
            404 => "not_found",
            409 => "conflict",
            412 => "stale_revision",
            422 => "validation_failed",
            429 => "rate_limited",
            503 => "service_unavailable",
            >= 500 => "internal_error",
            _ => "request_failed"
        };

        // Do not forward arbitrary fields in explicit server-error results.
        if (status >= 500)
        {
            var safe = Create(http, status.Value, code);
            if (problem.Extensions.TryGetValue("retryAfter", out var retry) && retry is int seconds && seconds >= 0)
            {
                safe.Extensions["retryAfter"] = seconds;
            }

            return ToResult(safe);
        }

        // Project validation details first, then emit a plain ProblemDetails. Serializing
        // ValidationProblemDetails itself would always expose the obsolete errors dictionary.
        problem.Status = status;
        // Only the canonical field projection may populate fieldErrors.
        problem.Extensions.Remove("fieldErrors");
        AddMetadata(problem, http, code);
        var normalized = new ProblemDetails
        {
            Status = status,
            Title = code,
            Type = IsStandardProblemType(problem.Type) ? problem.Type : null,
            // The canonical localized message is safe even if a caller supplied diagnostic text.
            Detail = problem.Detail == null ? null : (string)problem.Extensions["message"]
        };
        foreach (var (key, extension) in problem.Extensions)
        {
            if (key is "code" or "message" or "traceId" or "fieldErrors" or "warnings" or "blockers" or "conflicts" or "sessionId" ||
                key == "retryAfter" && extension is int seconds && seconds >= 0)
            {
                normalized.Extensions[key] = extension;
            }
        }

        return ToResult(normalized);
    }

    private static bool IsStandardProblemType(string value)
        => value == "about:blank" || value != null && Regex.IsMatch(value,
            @"\Ahttps://(?:tools\.ietf\.org/html|www\.rfc-editor\.org/rfc)/rfc[0-9]+#section-[0-9.]+\z");

    private static bool IsStableCode(string value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= 100 && Regex.IsMatch(value, "^[a-z][a-z0-9]*(?:_[a-z0-9]+)+$");

    internal static ProblemDetails Create(HttpContext http, int status, string code)
    {
        bool persian = CustomerErrorMessages.UsePersian(http.Request);
        var problem = CustomerProblemResponse.Create(http, status, code, persian);
        AddFieldErrors(problem, http, code, persian);
        return problem;
    }

    private static void AddMetadata(ProblemDetails problem, HttpContext http, string code)
    {
        bool persian = CustomerErrorMessages.UsePersian(http.Request);
        CustomerProblemResponse.ApplyMetadata(problem, http, code, persian);
        AddFieldErrors(problem, http, code, persian);
    }

    private static void AddFieldErrors(ProblemDetails problem, HttpContext http, string code, bool persian)
    {
        if (problem.Status is 400 or 403 or 409 or 422)
            CustomerFieldErrors.Add(problem, http, code, persian);
    }

    private static ObjectResult ToResult(ProblemDetails problem)
        => new(problem) { StatusCode = problem.Status, ContentTypes = { ContentType } };
}
