using System.Text.Json;
using BonakMarket.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BonakMarket.Identity.Serialization;

/// <summary>Registers scoped customer JSON input and output formatters without changing native MVC.</summary>
public static class IdentityJsonConfiguration
{
    /// <summary>Accepts both input casings and emits camelCase for Identity v1 success responses.</summary>
    public static IServiceCollection AddIdentityJson(this IServiceCollection services)
    {
        services.AddSingleton<IdentityJsonResponseFilter>();
        services.AddOptions<MvcOptions>()
            .PostConfigure<IOptions<JsonOptions>, ILogger<SystemTextJsonInputFormatter>>(
                (mvc, native, logger) =>
                {
                    var options = new JsonOptions
                    {
                        AllowInputFormatterExceptionMessages = native.Value.AllowInputFormatterExceptionMessages
                    };
                    options.JsonSerializerOptions.ApplyFrom(native.Value.JsonSerializerOptions);
                    options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
                    options.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
                    mvc.InputFormatters.Insert(0, new IdentityJsonInputFormatter(options, logger));
                    mvc.Filters.AddService<IdentityJsonResponseFilter>();
                });

        return services;
    }
}
