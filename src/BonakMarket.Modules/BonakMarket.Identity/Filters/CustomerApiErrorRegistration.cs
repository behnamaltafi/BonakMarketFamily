using BonakMarket.Identity.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace BonakMarket.Identity.Filters;

/// <summary>Registers the canonical customer API error boundary for MVC and unhandled exceptions.</summary>
public static class CustomerApiErrorRegistration
{
    /// <summary>Adds the customer result filter and exception handler without changing other routes.</summary>
    public static IServiceCollection AddCustomerApiErrors(this IServiceCollection services)
    {
        services.Configure<MvcOptions>(options => options.Filters.Add(new CustomerApiProblemFilter()));
        services.AddExceptionHandler<CustomerExceptionHandler>();
        return services;
    }
}
