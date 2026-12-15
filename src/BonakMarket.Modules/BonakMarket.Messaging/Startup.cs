using Microsoft.Extensions.DependencyInjection;
using BonakMarket.Engine;
using BonakMarket.Engine.Builders;
using BonakMarket.Data;
using BonakMarket.Core.Data;
using BonakMarket.Core.Messaging;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Data;
using BonakMarket.Messaging.Services;
using BonakMarket.Messaging.Tasks;
using BonakMarket.Messaging.Monitoring;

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
        services.AddScoped<SmsDispatchFence>();
        services.AddScoped<IMessageTransport, OrderSmsTransport>();
        services.AddMessageHandler<OrderSmsIntent, OrderSmsIntentHandler>(
            OrderSmsIntent.IntentType, OrderSmsIntent.Version, "notifications.order-sms");
        services.AddScoped<InboxHandlerExecutor>();
        services.AddScoped<MessageClaimStore>();
        services.AddScoped<InboxProcessor>();
        services.AddScoped<MessageAdminQueries>();
        services.AddScoped<NotificationTaskStatusReader>();
        services.AddScoped<MessageAdminActions>();
        services.AddScoped<MessageRetentionService>();
        services.AddScoped<StockNotificationBatchProcessor>();
        services.AddScoped<ShoppingListEvaluationScope>();
        services.AddScoped<ShoppingListObservationEvaluator>();
        services.AddScoped<ShoppingListNotificationBatchProcessor>();
        services.AddScoped<IMessageTransport, StockSmsTransport>();
        services.AddScoped<OutboxDispatcher>();
        services.AddSingleton<MessageRetryPolicy>();
        services.AddSingleton<MessagingReadiness>();
        services.AddSingleton<MessagingWorkerHealth>();

        if (appContext.IsInstalled && appContext.IsWebHost &&
            appContext.ModuleCatalog.HasModule("BonakMarket.Messaging"))
        {
            services.AddScoped<IOrderSmsNotificationStager, OrderSmsNotificationStager>();
            services.AddHostedService<MessagingWorker>();
            services.AddHealthChecks().AddCheck<MessagingHealthCheck>("bonakmarket_messaging", tags: new[] { "messaging" });
        }
        services.AddTransient<IDbContextConfigurationSource<SmartDbContext>, MessagingModelConfigurer>();
    }
}
