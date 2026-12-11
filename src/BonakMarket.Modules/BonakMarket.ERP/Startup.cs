using System.Net.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BonakMarket.Core.Data;
using BonakMarket.Data;
using BonakMarket.Data.Providers;
using BonakMarket.Engine;
using BonakMarket.Engine.Builders;
using BonakMarket.ERP.Authentication;
using BonakMarket.ERP.Infrastructure;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Providers.Varanegar;
using BonakMarket.ERP.Services;
using BonakMarket.Messaging.Contracts;
using BonakMarket.PaymentGateway.Contracts;

namespace BonakMarket.ERP;
internal sealed class Startup : StarterBase
{
    public override void ConfigureServices(IServiceCollection services, IApplicationContext appContext)
    {
        services.AddHttpClient("BonakMarket.ERP").RemoveAllLoggers().ConfigurePrimaryHttpMessageHandler(
            () => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddMemoryCache();
        services.AddSingleton<ErpEndpointPolicy>();
        services.AddSingleton<ErpTokenCache>();
        services.AddScoped<ErpHttpTransport>();
        services.AddScoped<ErpHttpClient>();
        services.AddScoped<IErpAuthenticator, VaranegarAuthenticator>();
        services.AddScoped<IErpAuthenticator, NoAuthentication>();
        services.AddScoped<ErpAuthenticationResolver>();
        services.AddScoped<VaranegarODataClient>();
        services.AddScoped<IErpProvider, VaranegarProvider>();
        services.AddScoped<IErpProvider, VaranegarCustomerProvider>();
        services.AddScoped<IErpProvider, VaranegarSalesProvider>();
        services.AddScoped<ErpSalesService>();
        services.AddScoped<IErpProvider, VaranegarSalesWriteProvider>();
        services.AddScoped<ErpSalesWriteService>();
        services.AddScoped<ErpSalesWriteJournal>();
        services.AddScoped<ErpNativeOrderGuard>();
        services.AddScoped<ErpNativeOrderQueue>();
        services.AddScoped<ErpPaymentAutomation>();
        services.AddScoped<ErpReceiptAutomation>();
        services.AddMessageHandler<PaymentAppliedMessage, ErpPaymentAppliedHandler>(
            PaymentAppliedMessage.MessageType, PaymentAppliedMessage.Version, ErpPaymentAppliedHandler.ConsumerName);
        services.AddScoped<ErpNativeOrderQueueRunner>();
        services.AddScoped<ErpOrderReconciliationService>();
        services.AddScoped<ErpProviderResolver>();
        services.AddScoped<ErpCatalogService>();
        services.AddScoped<ErpCatalogApplicationService>();
        services.AddScoped<ErpContractPriceSync>();
        services.AddScoped<ErpContractPriceReader>();
        services.AddScoped<ErpCustomerService>();
        services.AddScoped<ErpLocalCustomerReader>();
        services.AddScoped<ErpCustomerMappingService>();
        services.AddScoped<ErpCustomerRetryRunner>();
        services.AddScoped<ErpOperationRouter>();
        services.AddScoped<ErpOperationLock>();
        services.AddScoped<ErpOperationRunner>();
        services.AddScoped<ErpDraftProductService>();
        services.AddSingleton<ErpSecrets>();
        services.AddSingleton<ErpProtectedMetadata>();
        services.AddTransient<IDbContextConfigurationSource<SmartDbContext>, ErpModelConfigurer>();
    }

    private sealed class ErpModelConfigurer : IDbContextConfigurationSource<SmartDbContext>
    {
        public void Configure(IServiceProvider services, DbContextOptionsBuilder builder)
            => builder.UseDbFactory(factory => factory.AddModelAssembly(typeof(ErpConnection).Assembly));
    }
}
