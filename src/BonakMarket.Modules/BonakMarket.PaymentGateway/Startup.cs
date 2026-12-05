using System;
using System.Net.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BonakMarket.Core.Data;
using BonakMarket.Data;
using BonakMarket.Data.Providers;
using BonakMarket.Engine;
using BonakMarket.Engine.Builders;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Services;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.PaymentGateway;

internal sealed class Startup : StarterBase
{
    public override void ConfigureServices(IServiceCollection services, IApplicationContext appContext)
    {
        // No retry policy, redirects, cookies or HTTP logging for bank credentials and tokens.
        services.AddHttpClient<PardakhtNovinClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
            client.MaxResponseContentBufferSize = 65536;
        }).RemoveAllLoggers().ConfigurePrimaryHttpMessageHandler(
            () => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddScoped<PardakhtNovinConfigurationService>();
        services.AddScoped<ZarinpalConfigurationService>();
        services.AddScoped<ZarinpalCredentialResolver>();
        services.AddHttpClient<ZarinpalClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
            client.MaxResponseContentBufferSize = 65536;
        }).RemoveAllLoggers().ConfigurePrimaryHttpMessageHandler(
            () => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddScoped<BehpardakhtConfigurationService>();
        services.AddScoped<BehpardakhtCredentialResolver>();
        services.AddHttpClient<BehpardakhtClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
            client.MaxResponseContentBufferSize = 65536;
        }).RemoveAllLoggers().ConfigurePrimaryHttpMessageHandler(
            () => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddScoped<PardakhtNovinCredentialResolver>();
        services.AddScoped<StorefrontPaymentQueries>();
        services.AddScoped<PardakhtNovinPlacementResolver>();
        services.AddScoped<OnlinePaymentPlacementResolver>();
        services.AddScoped<PaymentReconciliationQueries>();
        services.AddScoped<PaymentHistoryQueries>();
        services.AddTransient<IDbContextConfigurationSource<SmartDbContext>, PaymentModelConfigurer>();
    }

    private sealed class PaymentModelConfigurer : IDbContextConfigurationSource<SmartDbContext>
    {
        public void Configure(IServiceProvider services, DbContextOptionsBuilder builder)
            => builder.UseDbFactory(factory => factory.AddModelAssembly(typeof(PaymentAttempt).Assembly));
    }
}
