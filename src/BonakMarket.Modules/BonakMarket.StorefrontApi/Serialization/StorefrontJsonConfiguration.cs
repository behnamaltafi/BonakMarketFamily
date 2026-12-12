using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BonakMarket.StorefrontApi.Serialization;

internal static class StorefrontJsonConfiguration
{
    internal static IServiceCollection AddStorefrontJson(this IServiceCollection services)
    {
        // Run after native MVC has registered its formatters; leave the fallback formatters intact.
        services.AddOptions<MvcOptions>()
            .PostConfigure<IOptions<JsonOptions>, ILogger<SystemTextJsonInputFormatter>>(
                (mvc, native, logger) =>
                {
                    var options = StorefrontJsonOptions.CreateRequestOptions(native.Value);
                    mvc.InputFormatters.Insert(0, new StorefrontJsonInputFormatter(options, logger));
                });

        return services;
    }
}
