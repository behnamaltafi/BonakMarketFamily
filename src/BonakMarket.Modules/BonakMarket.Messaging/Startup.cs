using Microsoft.Extensions.DependencyInjection;
using BonakMarket.Engine;
using BonakMarket.Engine.Builders;
using BonakMarket.Data;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Data;
using BonakMarket.Messaging.Services;
using BonakMarket.Messaging.Tasks;

namespace BonakMarket.Messaging;

internal sealed class Startup : StarterBase
{
    public override int Order => StarterOrdering.Late;

    public override void ConfigureServices(IServiceCollection services, IApplicationContext appContext)
    {
        services.AddScoped<IOutboxPublisher, OutboxPublisher>();
        services.AddScoped<InboxStager>();
        services.AddSingleton<MessageHandlerRegistry>();
        services.AddScoped<IInboxReceiver, InboxReceiver>();
        services.AddScoped<IMessageTransport, LocalMessageTransport>();
        services.AddScoped<InboxHandlerExecutor>();
        services.AddScoped<MessageClaimStore>();
        services.AddScoped<InboxProcessor>();
        services.AddScoped<MessageAdminQueries>();
        services.AddScoped<MessageAdminActions>();
        services.AddScoped<MessageRetentionService>();
        services.AddScoped<OutboxDispatcher>();
        services.AddSingleton<MessageRetryPolicy>();
        services.AddSingleton<MessagingReadiness>();

        if (appContext.IsInstalled && appContext.IsWebHost &&
            appContext.ModuleCatalog.HasModule("BonakMarket.Messaging"))
        {
            services.AddHostedService<MessagingWorker>();
        }
        services.AddTransient<IDbContextConfigurationSource<SmartDbContext>, MessagingModelConfigurer>();
    }
}
