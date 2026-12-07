using System.Data;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Contracts;

namespace BonakMarket.Messaging.Services;

internal sealed class InboxReceiver(
    SmartDbContext db, MessageHandlerRegistry registry, InboxStager stager) : IInboxReceiver
{
    public async Task<bool> ReceiveAsync(
        MessageEnvelope message, string consumerName, CancellationToken cancellationToken = default)
    {
        MessageValidation.Validate(message, consumerName);
        MessageValidation.ValidateConsumerName(consumerName);
        registry.Resolve(message, consumerName);
        DeliveryScope.EnsureClean(db);

        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        try
        {
            var count = await stager.StageAsync(message, new[] { consumerName }, cancellationToken);
            await DeliveryScope.SaveStagedAsync(db, count, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return count != 0;
        }
        finally
        {
            // The context belongs only to delivery; rollback is performed by
            // transaction disposal if commit did not succeed.
            db.ChangeTracker.Clear();
        }
    }
}
