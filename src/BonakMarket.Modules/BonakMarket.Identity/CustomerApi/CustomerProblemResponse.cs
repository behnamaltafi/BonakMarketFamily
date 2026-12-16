using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BonakMarket.Identity.CustomerApi;

/// <summary>Constructs the shared customer error envelope for MVC and middleware responses.</summary>
internal static class CustomerProblemResponse
{
    internal const string ContentType = "application/problem+json";

    internal static string GetTraceId(HttpContext http)
        => Activity.Current?.Id ?? http.TraceIdentifier;

    internal static ProblemDetails Create(HttpContext http, int status, string code, bool persian)
    {
        var problem = new ProblemDetails { Status = status, Title = code };
        ApplyMetadata(problem, http, code, persian);
        return problem;
    }

    internal static void ApplyMetadata(ProblemDetails problem, HttpContext http, string code, bool persian)
    {
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = GetTraceId(http);
        problem.Extensions["message"] = CustomerErrorMessages.Get(code, persian);
    }
}
