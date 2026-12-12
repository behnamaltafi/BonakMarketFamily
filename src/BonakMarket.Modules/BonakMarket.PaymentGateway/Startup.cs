using System;
using System.Net.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BonakMarket.Core.Data;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Checkout.Orders;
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
        AddBankClient<PardakhtNovinClient>(services);
        services.AddScoped<PardakhtNovinConfigurationService>();
        services.AddScoped<ZarinpalConfigurationService>();
        AddBankClient<ZarinpalClient>(services);
        services.AddScoped<BehpardakhtConfigurationService>();
        AddBankClient<BehpardakhtClient>(services);
        services.AddScoped<StorefrontPaymentQueries>();
        services.AddScoped<OnlinePaymentPlacementResolver>();
        // Native provider activation governs new payment starts.
        services.AddScoped(sp => new OnlinePaymentCoordinator<string, string>(
            sp.GetRequiredService<SmartDbContext>(), sp.GetRequiredService<IPaymentService>(),
            OnlinePaymentAdapters.PardakhtNovin(sp.GetRequiredService<PardakhtNovinConfigurationService>(),
                sp.GetRequiredService<PardakhtNovinClient>())));
        services.AddScoped(sp => new OnlinePaymentCoordinator<string, ZarinpalCallbackInput>(
            sp.GetRequiredService<SmartDbContext>(), sp.GetRequiredService<IPaymentService>(),
            OnlinePaymentAdapters.Zarinpal(sp.GetRequiredService<ZarinpalConfigurationService>(),
                sp.GetRequiredService<ZarinpalClient>())));
        services.AddScoped(sp => new OnlinePaymentCoordinator<BehpardakhtCredentials, BehpardakhtCallbackInput>(
            sp.GetRequiredService<SmartDbContext>(), sp.GetRequiredService<IPaymentService>(),
            OnlinePaymentAdapters.Behpardakht(sp.GetRequiredService<BehpardakhtConfigurationService>(),
                sp.GetRequiredService<BehpardakhtClient>())));
        services.AddScoped<OnlinePaymentLifecycle>();
        services.AddScoped<OnlinePaymentSettlementService>();
        services.AddScoped<OnlinePaymentEndpointWorker>();
        services.AddScoped<StorefrontPaymentEndpoints>();
        services.AddScoped<PaymentReconciliationQueries>();
        services.AddScoped<PaymentRecoveryWorker>();
        services.AddScoped<IPaymentRefundService, PaymentRefundService>();
        services.AddScoped<IOrderRefundGuard, NativeOrderRefundGuard>();
        services.AddScoped<IPardakhtNovinInquiryService, PardakhtNovinInquiryService>();
        services.AddScoped<PaymentHistoryQueries>();
        services.AddScoped<PaymentGatewayAdminService>();
        services.AddTransient<IDbContextConfigurationSource<SmartDbContext>, PaymentModelConfigurer>();
    }

    private static void AddBankClient<TClient>(IServiceCollection services) where TClient : class
    {
        services.AddHttpClient<TClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
            client.MaxResponseContentBufferSize = BankResponseReader.MaxBodyBytes;
        }).RemoveAllLoggers().ConfigurePrimaryHttpMessageHandler(
            () => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
    }

    private sealed class PaymentModelConfigurer : IDbContextConfigurationSource<SmartDbContext>
    {
        public void Configure(IServiceProvider services, DbContextOptionsBuilder builder)
            => builder.UseDbFactory(factory => factory.AddModelAssembly(typeof(PaymentAttempt).Assembly));
    }
}
