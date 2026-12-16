using BonakMarket.Identity.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.Logging;

namespace BonakMarket.Identity.Serialization;

/// <summary>Reads Identity v1 JSON without affecting native MVC, other modules or response casing.</summary>
internal sealed class IdentityJsonInputFormatter : SystemTextJsonInputFormatter
{
    public IdentityJsonInputFormatter(JsonOptions options, ILogger<SystemTextJsonInputFormatter> logger)
        : base(options, logger)
    {
    }

    public override bool CanRead(InputFormatterContext context)
    {
        var http = context.HttpContext;
        var action = http.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();

        return action != null
            && action.ControllerTypeInfo.Assembly == typeof(AuthApiController).Assembly
            && http.Request.Path.StartsWithSegments("/api/identity/v1")
            && base.CanRead(context);
    }
}
