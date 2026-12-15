using BonakMarket.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BonakMarket.Identity.Serialization;

/// <summary>Registers a customer-only JSON input formatter while preserving native response serialization.</summary>
public static class IdentityJsonConfiguration
{
    /// <summary>Accepts camelCase and PascalCase on Identity v1 request bodies only.</summary>
    public static IServiceCollection AddIdentityJson(this IServiceCollection services)
    {
        services.AddOptions<MvcOptions>()
            .PostConfigure<IOptions<JsonOptions>, ILogger<SystemTextJsonInputFormatter>>(
                (mvc, native, logger) =>
                {
                    var options = new JsonOptions
                    {
                        AllowInputFormatterExceptionMessages = native.Value.AllowInputFormatterExceptionMessages
                    };
                    options.JsonSerializerOptions.ApplyFrom(native.Value.JsonSerializerOptions);
                    options.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
                    mvc.InputFormatters.Insert(0, new IdentityJsonInputFormatter(options, logger));
                });

        return services;
    }
}
