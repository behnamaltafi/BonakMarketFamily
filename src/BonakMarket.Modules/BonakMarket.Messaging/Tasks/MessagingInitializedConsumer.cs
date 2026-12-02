using BonakMarket.Engine.Initialization;
using BonakMarket.Events;

namespace BonakMarket.Messaging.Tasks;

// Use the native initialization lifecycle. Do not query module tables while
// installation, migration or late seeding is still running.
internal sealed class MessagingInitializedConsumer(MessagingReadiness readiness) : IConsumer
{
    public void HandleEvent(ApplicationInitializedEvent message)
    {
        readiness.MarkReady();
    }
}
