using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Configuration;
using BonakMarket.Messaging.Domain;
using BonakMarket.Messaging.Models;

namespace BonakMarket.Messaging.Services;

public sealed class MessageAdminQueries(SmartDbContext db)
{
    public IQueryable<MessageRowModel> Rows(bool inbox)
    {
        if (inbox)
        {
            return db.Set<InboxMessage>().AsNoTracking().Select(x => new MessageRowModel
            {
                Id = x.Id, MessageId = x.MessageId, MessageType = x.MessageType,
                MessageVersion = x.MessageVersion, Route = x.ConsumerName, Status = (int)x.Status,
                Priority = x.Priority, AttemptCount = x.AttemptCount, MaxAttempts = x.MaxAttempts + x.ManualAttemptsGranted,
                CreatedOnUtc = x.ReceivedOnUtc, CompletedOnUtc = x.ProcessedOnUtc,
                NextRetryOnUtc = x.NextRetryOnUtc, CorrelationId = x.CorrelationId,
                LastError = x.LastError, StoreId = x.StoreId, RedactedOnUtc = x.RedactedOnUtc
            });
        }

        return db.Set<OutboxMessage>().AsNoTracking().Select(x => new MessageRowModel
        {
            Id = x.Id, MessageId = x.MessageId, MessageType = x.MessageType,
            MessageVersion = x.MessageVersion, Route = x.Destination, Status = (int)x.Status,
            Priority = x.Priority, AttemptCount = x.AttemptCount, MaxAttempts = x.MaxAttempts + x.ManualAttemptsGranted,
            CreatedOnUtc = x.CreatedOnUtc, CompletedOnUtc = x.PublishedOnUtc,
            NextRetryOnUtc = x.NextRetryOnUtc, CorrelationId = x.CorrelationId,
            LastError = x.LastError, StoreId = x.StoreId, RedactedOnUtc = x.RedactedOnUtc
        });
    }

    public IQueryable<MessageRowModel> Filter(bool inbox, bool deadLetter, MessageFilterModel filter)
    {
        var query = Rows(inbox);
        if (deadLetter)
            query = query.Where(x => x.Status == (int)InboxStatus.DeadLetter || x.Status == (int)InboxStatus.RequiresReview);
        if (filter.Status.HasValue)
            query = query.Where(x => x.Status == filter.Status.Value);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            string term = filter.Search.Trim();
            query = Guid.TryParse(term, out Guid id)
                ? query.Where(x => x.MessageId == id || x.CorrelationId == id)
                : query.Where(x => x.MessageType.Contains(term) || x.Route.Contains(term));
        }
        if (filter.CorrelationId.HasValue)
            query = query.Where(x => x.CorrelationId == filter.CorrelationId);
        if (filter.StoreId.HasValue)
            query = query.Where(x => x.StoreId == filter.StoreId);
        if (filter.FromUtc.HasValue)
            query = query.Where(x => x.CreatedOnUtc >= filter.FromUtc);
        if (filter.ToUtc.HasValue)
            query = query.Where(x => x.CreatedOnUtc <= filter.ToUtc);

        return query;
    }

    public async Task<MessageDashboardModel> DashboardAsync(MessagingSettings settings, CancellationToken ct)
    {
        var options = ProcessingOptions.From(settings);
        var outgoing = Rows(false);
        var incoming = Rows(true);
        // Both queue enums share the persisted status codes used by this combined projection.
        var combined = outgoing.Concat(incoming);
        var counts = await combined.GroupBy(x => x.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);
        int Count(int status) => counts.FirstOrDefault(x => x.Status == status)?.Count ?? 0;
        var waiting = combined.Where(x => x.Status == (int)InboxStatus.Received || x.Status == (int)InboxStatus.RetryScheduled);
        return new MessageDashboardModel
        {
            OutboxWaiting = await outgoing.CountAsync(x => x.Status == (int)InboxStatus.Received || x.Status == (int)InboxStatus.RetryScheduled, ct),
            InboxWaiting = await incoming.CountAsync(x => x.Status == (int)InboxStatus.Received || x.Status == (int)InboxStatus.RetryScheduled, ct),
            Processing = Count((int)InboxStatus.Processing), DeadLetter = Count((int)InboxStatus.DeadLetter), RequiresReview = Count((int)InboxStatus.RequiresReview),
            CompletedLastDay = await combined.CountAsync(x => x.Status == (int)InboxStatus.Processed && x.CompletedOnUtc >= DateTime.UtcNow.AddDays(-1), ct),
            OldestWaitingUtc = await waiting.MinAsync(x => (DateTime?)x.CreatedOnUtc, ct),
            ExpiredLeases = await db.Set<OutboxMessage>().CountAsync(x => x.Status == OutboxStatus.Processing && x.LockedUntilUtc <= DateTime.UtcNow, ct)
                + await db.Set<InboxMessage>().CountAsync(x => x.Status == InboxStatus.Processing && x.LockedUntilUtc <= DateTime.UtcNow, ct),
            DueMessages = await CountDueAsync(options, ct),
            RedactedMessages = await combined.CountAsync(x => x.RedactedOnUtc.HasValue, ct)
        };
    }

    internal async Task<int> CountDueAsync(ProcessingOptions options, CancellationToken ct)
    {
        int outgoing = options.OutboxEnabled
            ? await QueueQueries.DueOutbox(db, options.PartitionOrdering, options.AutomaticRetry).CountAsync(ct)
            : 0;
        int incoming = options.InboxEnabled
            ? await QueueQueries.DueInbox(db, options.PartitionOrdering, options.AutomaticRetry).CountAsync(ct)
            : 0;
        return outgoing + incoming;
    }

    public async Task<MessageDetailsModel> DetailsAsync(bool inbox, int id, int page, CancellationToken ct)
    {
        var message = await Rows(inbox).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (message == null)
            return null;

        var history = await db.Set<MessageHistory>().AsNoTracking()
            .Where(x => x.IsInbox == inbox && x.MessageRowId == id)
            .OrderByDescending(x => x.Id).Skip((page - 1) * 50).Take(51)
            .Select(x => new MessageHistoryRowModel
            {
                AttemptNumber = x.AttemptNumber, Action = x.Action, Outcome = x.Outcome,
                ErrorCode = x.ErrorCode, ActorCustomerId = x.ActorCustomerId, Reason = x.Reason,
                StartedOnUtc = x.StartedOnUtc, FinishedOnUtc = x.FinishedOnUtc
            }).ToListAsync(ct);

        return new MessageDetailsModel
        {
            IsInbox = inbox, Message = message, History = history.Take(50).ToList(),
            HistoryPage = page, HasMoreHistory = history.Count > 50
        };
    }
}
