using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using BonakMarket.Identity.Models;

namespace BonakMarket.Identity.Filters;

/// <summary>Shared error contract for MVC results and the customer exception handler.</summary>
internal static class CustomerApiProblemFactory
{
    internal const string ContentType = "application/problem+json";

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
        => Activity.Current?.Id ?? http.TraceIdentifier;

    internal static ProblemDetails Unexpected(HttpContext http)
        => Create(http, StatusCodes.Status500InternalServerError, "internal_error");

    internal static IActionResult Normalize(IActionResult result, HttpContext http, Lazy<CustomerApiWarningLocalizer> warningLocalizer = null)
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

        problem.Status = status;
        problem.Title = IsStableCode(problem.Title) ? problem.Title : code;
        problem.Detail = CustomerApiErrorLocalization.Message(code);
        if (problem is ValidationProblemDetails validation)
        {
            LocalizeValidation(validation);
        }
        LocalizeMessages(problem, warningLocalizer);
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = GetTraceId(http);
        return ToResult(problem);
    }

    private static void LocalizeMessages(ProblemDetails problem, Lazy<CustomerApiWarningLocalizer> warningLocalizer)
    {
        if (problem.Extensions.TryGetValue("blockers", out var blockers) && blockers is IEnumerable<string> blockerCodes)
            problem.Extensions["blockerMessages"] = blockerCodes.Select(CustomerApiWarningLocalizer.CodeMessage).ToArray();

        if (problem.Extensions.TryGetValue("warnings", out var warnings) && warnings is IEnumerable<string> warningValues)
        {
            var localized = warningLocalizer == null
                ? CustomerApiWarningLocalizer.TranslateWithoutNative(warningValues)
                : warningLocalizer.Value.Translate(warningValues);
            problem.Extensions["warnings"] = localized.Warnings;
            problem.Extensions["warningMessages"] = localized.Messages;
        }
    }

    private static void LocalizeValidation(ValidationProblemDetails problem)
    {
        var codes = new Dictionary<string, string[]>();
        foreach (var field in problem.Errors.Keys.ToArray())
        {
            var messages = problem.Errors[field];
            var stableCodes = messages.Where(x => IsStableCode(x) || CustomerApiErrorLocalization.IsKnownCode(x)).ToArray();
            if (stableCodes.Length > 0)
                codes[field] = stableCodes;

            problem.Errors[field] = messages.Select(CustomerApiErrorLocalization.ValidationMessage).ToArray();
        }

        if (codes.Count > 0)
            problem.Extensions["errorCodes"] = codes;
    }

    private static bool IsStableCode(string value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= 100 && Regex.IsMatch(value, "^[a-z][a-z0-9]*(?:_[a-z0-9]+)+$");

    internal static ProblemDetails Create(HttpContext http, int status, string code)
    {
        var problem = new ProblemDetails { Status = status, Title = code, Detail = CustomerApiErrorLocalization.Message(code) };
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = GetTraceId(http);
        return problem;
    }

    private static ObjectResult ToResult(ProblemDetails problem)
        => new(problem) { StatusCode = problem.Status, ContentTypes = { ContentType } };
}
