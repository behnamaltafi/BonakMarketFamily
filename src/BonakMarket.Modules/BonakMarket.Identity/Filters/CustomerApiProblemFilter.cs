using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BonakMarket.Identity.Filters;

/// <summary>Normalizes MVC client errors for the two canonical customer APIs only.
/// Identity owns the shared customer HTTP boundary; legacy, admin and OData routes are not affected.</summary>
public sealed class CustomerApiProblemFilter(Lazy<CustomerApiWarningLocalizer> warningLocalizer = null) : IAlwaysRunResultFilter, IOrderedFilter
{
    public int Order => int.MaxValue;

    public static bool IsCanonicalPath(PathString path) =>
        path.StartsWithSegments("/api/identity/v1") || path.StartsWithSegments("/api/storefront/v1");

    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (IsCanonicalPath(CustomerApiProblemFactory.GetOriginalPath(context.HttpContext)))
            context.Result = CustomerApiProblemFactory.Normalize(context.Result, context.HttpContext, warningLocalizer);
    }

    public void OnResultExecuted(ResultExecutedContext context) { }

    /// <summary>Creates a localized customer error for middleware outside MVC.</summary>
    public static ProblemDetails CreateProblem(HttpContext http, int status, string code)
        => CustomerApiProblemFactory.Create(http, status, code);

    /// <summary>Normalizes an MVC error using the shared customer response contract.</summary>
    public static IActionResult Normalize(IActionResult result, HttpContext http)
        => CustomerApiProblemFactory.Normalize(result, http);
}
