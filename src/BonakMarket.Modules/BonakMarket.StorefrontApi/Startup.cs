using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using BonakMarket.StorefrontApi.Filters;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Data;
using BonakMarket.Data.Providers;
using BonakMarket.StorefrontApi.Domain;
using BonakMarket.Engine;
using BonakMarket.Engine.Builders;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.StorefrontApi.Queries;
using BonakMarket.StorefrontApi.Swagger;
using BonakMarket.StorefrontApi.Serialization;

namespace BonakMarket.StorefrontApi;

internal sealed class Startup : StarterBase
{
    public override int Order => StarterOrdering.Late;

    public override void ConfigureServices(IServiceCollection services, IApplicationContext appContext)
    {
        services.AddScoped<StorefrontRequestContext>();
        services.AddScoped<ProductCatalogQueries>();
        services.AddScoped<ProductCatalogData>();
        services.AddScoped<ProductCatalogMapper>();
        services.AddScoped<CatalogFacade>();
        services.AddScoped<CatalogQueries>();
        services.AddScoped<OrderCancellationService>();
        services.AddScoped<OrderQueries>();
        services.AddScoped<CustomerNotificationFacade>();
        services.AddScoped<CustomerFeedbackFacade>();
        services.AddScoped<CartStateReader>();
        services.AddScoped<CartAdjustments>();
        services.AddScoped<CartFacade>();
        services.AddScoped<SavedListFacade>();
        services.AddScoped<CheckoutDraftStore>();
        services.AddScoped<CheckoutPlacementEvidenceStore>();
        services.AddScoped<CheckoutAttemptStore>();
        services.AddScoped<CheckoutReviewService>();
        services.AddScoped<CheckoutAddressChecks>();
        services.AddScoped<CheckoutSessionState>();
        services.AddScoped<CheckoutOptions>();
        services.AddScoped<CheckoutDeliveryService>();
        services.AddScoped<OfflineCheckoutEligibility>();
        services.AddScoped<GuestCartService>();
        services.AddScoped<GuestCartSqlLock>();
        services.AddTransient<IDbContextConfigurationSource<SmartDbContext>, GuestCartModelConfigurer>();
        services.AddStorefrontSwagger();
        services.AddStorefrontJson();
        services.AddScoped<StorefrontMessageFilter>();
        services.Configure<MvcOptions>(options => options.Filters.AddService<StorefrontMessageFilter>());
    }

    public override void BuildPipeline(RequestPipelineBuilder builder)
    {
        if (!builder.ApplicationContext.IsInstalled) return;
        builder.Configure(StarterOrdering.BeforeRoutingMiddleware, app =>
            app.UseStorefrontSwagger(builder.ApplicationContext.HostEnvironment));
        builder.Configure(StarterOrdering.BeforeWorkContextMiddleware + 1, app =>
            app.UseMiddleware<GuestCartMiddleware>());
    }

    private sealed class GuestCartModelConfigurer : IDbContextConfigurationSource<SmartDbContext>
    {
        public void Configure(IServiceProvider services, DbContextOptionsBuilder builder) =>
            builder.UseDbFactory(factory => factory.AddModelAssembly(typeof(GuestCartToken).Assembly));
    }
}
