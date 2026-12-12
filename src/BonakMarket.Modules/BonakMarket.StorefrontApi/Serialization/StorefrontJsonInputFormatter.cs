using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.Logging;
using BonakMarket.StorefrontApi.Controllers;

namespace BonakMarket.StorefrontApi.Serialization;

/// <summary>Reads customer JSON without changing the host's native input formatter.</summary>
internal sealed class StorefrontJsonInputFormatter : SystemTextJsonInputFormatter
{
    public StorefrontJsonInputFormatter(JsonOptions options, ILogger<SystemTextJsonInputFormatter> logger)
        : base(options, logger)
    {
    }

    public override bool CanRead(InputFormatterContext context)
    {
        var action = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();

        return action != null
            && typeof(StorefrontController).IsAssignableFrom(action.ControllerTypeInfo.AsType())
            && base.CanRead(context);
    }
}
