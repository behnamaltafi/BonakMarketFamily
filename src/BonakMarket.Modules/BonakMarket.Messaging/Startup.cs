using Microsoft.Extensions.DependencyInjection;
using BonakMarket.Engine;
using BonakMarket.Engine.Builders;
using BonakMarket.Data;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Data;
using BonakMarket.Messaging.Services;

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
        services.AddTransient<IDbContextConfigurationSource<SmartDbContext>, MessagingModelConfigurer>();
    }
}
