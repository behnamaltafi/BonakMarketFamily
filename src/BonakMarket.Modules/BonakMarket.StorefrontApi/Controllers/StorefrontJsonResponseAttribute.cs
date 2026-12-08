using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Formatters;

namespace BonakMarket.StorefrontApi.Controllers;

/// <summary>Applies the customer JSON contract without changing native MVC or OData formatters.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
internal sealed class StorefrontJsonResponseAttribute : Attribute, IAlwaysRunResultFilter
{
    private static readonly SystemTextJsonOutputFormatter Formatter = new(new JsonSerializerOptions(JsonSerializerDefaults.Web));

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
}
