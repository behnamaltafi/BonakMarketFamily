using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

internal static class MessageHistoryStore
{
    internal static async Task StartAsync(SmartDbContext db, bool inbox, QueueClaim claim, CancellationToken ct)
    {
        await CloseAbandonedAsync(db, inbox, claim.Id, ct);
        db.Set<MessageHistory>().Add(new MessageHistory
        {
            IsInbox = inbox,
            MessageRowId = claim.Id,
            AttemptNumber = claim.AttemptCount,
            LockId = claim.LockId,
            Action = "attempt",
            Outcome = "processing",
            StartedOnUtc = DateTime.UtcNow
        });
        await DeliveryScope.SaveStagedAsync(db, 1, ct);
        db.ChangeTracker.Clear();
    }

    internal static Task<int> CloseAbandonedAsync(SmartDbContext db, bool inbox, int id, CancellationToken ct)
        => db.Set<MessageHistory>().Where(x => x.IsInbox == inbox && x.MessageRowId == id &&
            x.Action == "attempt" && x.FinishedOnUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Outcome, "expired")
                .SetProperty(x => x.ErrorCode, "lease_expired")
                .SetProperty(x => x.FinishedOnUtc, x => (DateTime?)DateTime.UtcNow), ct);

    internal static Task<int> FinishAsync(SmartDbContext db, bool inbox, int id, Guid owner,
        string outcome, string code, CancellationToken ct)
        => db.Set<MessageHistory>().Where(x => x.IsInbox == inbox && x.MessageRowId == id &&
            x.LockId == owner && x.FinishedOnUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Outcome, outcome)
                .SetProperty(x => x.ErrorCode, code)
                .SetProperty(x => x.FinishedOnUtc, x => (DateTime?)DateTime.UtcNow), ct);
}
