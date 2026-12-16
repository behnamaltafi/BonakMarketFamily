using System.Text.Json;
using BonakMarket.Identity.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.Options;

namespace BonakMarket.Identity.Serialization;

/// <summary>Applies camelCase to Identity v1 success DTOs while retaining native JSON semantics.</summary>
internal sealed class IdentityJsonResponseFilter : IResultFilter
{
    private readonly SystemTextJsonOutputFormatter _formatter;

    public IdentityJsonResponseFilter(IOptions<JsonOptions> native)
    {
        // Preserve the host converters, reference handling and null/default omission.
        var options = new JsonSerializerOptions(native.Value.JsonSerializerOptions)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };
        _formatter = new SystemTextJsonOutputFormatter(options);
    }

    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.ActionDescriptor is not ControllerActionDescriptor action ||
            action.ControllerTypeInfo.Assembly != typeof(AuthApiController).Assembly ||
            !context.HttpContext.Request.Path.StartsWithSegments("/api/identity/v1") ||
            context.Result is not ObjectResult result ||
            result.Value == null || result.Value is ProblemDetails || result.StatusCode is >= 400)
            return;

        // CreatedAtAction keeps its status and Location header; files and bodyless results are untouched.
        result.Formatters.Clear();
        result.Formatters.Add(_formatter);
    }

    public void OnResultExecuted(ResultExecutedContext context) { }
}
