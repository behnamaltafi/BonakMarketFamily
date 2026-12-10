using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using BonakMarket.Identity.Filters;

namespace BonakMarket.Identity.Security;

/// <summary>Handles unexpected customer API errors without exposing exception data.</summary>
internal sealed class CustomerExceptionHandler(ILogger<CustomerExceptionHandler> logger) : IExceptionHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <inheritdoc />
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (!CustomerApiProblemFilter.IsCanonicalPath(CustomerApiProblemFactory.GetOriginalPath(httpContext)) ||
            httpContext.Response.HasStarted || httpContext.RequestAborted.IsCancellationRequested)
        {
            return false;
        }

        var problem = CustomerApiProblemFactory.Unexpected(httpContext);
        // .NET 10 suppresses middleware diagnostics for handled exceptions by default.
        logger.LogError(exception, "Unhandled customer API exception. TraceId: {TraceId}", CustomerApiProblemFactory.GetTraceId(httpContext));

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        httpContext.Response.Headers.CacheControl = "no-store";
        await httpContext.Response.WriteAsJsonAsync(problem, JsonOptions, CustomerApiProblemFactory.ContentType, cancellationToken);
        return true;
    }
}
