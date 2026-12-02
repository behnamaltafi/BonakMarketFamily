using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;

namespace BonakMarket.Messaging.Services;

internal sealed class OutboxDispatcher(
    SmartDbContext db, MessageClaimStore claims, IEnumerable<IMessageTransport> transports)
{
    internal async Task<bool> DispatchAsync(QueueClaim claim, ProcessingOptions options, CancellationToken ct)
    {
        DeliveryScope.EnsureClean(db);
        if (await claims.RenewOutboxAsync(claim, options.LeaseSeconds, ct) != 1)
        {
            return false;
        }

        var destination = await QueueQueries.OwnedOutbox(db, claim).AsNoTracking()
            .Select(x => x.Destination).SingleOrDefaultAsync(ct);
        if (destination == null)
        {
            return false;
        }

        var transport = transports.SingleOrDefault(x => x.Destination == destination)
            ?? throw new MessageRoutingException("message_transport_not_found");

        return await transport.DispatchAsync(claim.Id, claim.LockId, ct);
    }
}
