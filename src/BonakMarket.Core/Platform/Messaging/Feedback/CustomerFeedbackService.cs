using System.Data;
using BonakMarket.Collections;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Security;
using BonakMarket.Data.Caching;

namespace BonakMarket.Core.Messaging;

/// <summary>Authoritative private feedback lifecycle shared by Admin and Storefront.</summary>
public sealed class CustomerFeedbackService(IDbContextFactory<SmartDbContext> factory, IPermissionService permissions)
{
    /// <summary>List authorized conversations, newest activity first.</summary>
    public async Task<IPagedList<CustomerFeedback>> ListAsync(Customer actor, int storeId, bool staff, int pageIndex,
        int pageSize, CustomerFeedbackStatus? status = null, int? customerId = null, int? orderId = null, CancellationToken ct = default)
    {
        ValidatePage(pageIndex, pageSize);
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = (await ScopeAsync(db, actor, storeId, staff, false, ct)).AsNoTracking().AsNoCaching();
        if (status.HasValue)
        {
            query = query.Where(x => x.Status == status.Value);
        }
        if (staff && customerId.HasValue)
        {
            query = query.Where(x => x.CustomerId == customerId.Value);
        }
        if (orderId.HasValue)
        {
            query = query.Where(x => x.OrderId == orderId.Value);
        }
        return await LoadPageAsync(query.OrderByDescending(x => x.UpdatedOnUtc).ThenByDescending(x => x.Id), pageIndex, pageSize, ct);
    }

    /// <summary>Read a scoped conversation and a bounded message page, oldest first.</summary>
    public async Task<CustomerFeedbackDetails> GetAsync(Customer actor, int storeId, bool staff, int id,
        int pageIndex, int pageSize, CancellationToken ct = default)
    {
        ValidatePage(pageIndex, pageSize);
        await using var db = await factory.CreateDbContextAsync(ct);
        var scoped = (await ScopeAsync(db, actor, storeId, staff, false, ct)).AsNoTracking().AsNoCaching().Where(x => x.Id == id);
        var feedback = await scoped.SingleOrDefaultAsync(ct) ?? throw new CustomerFeedbackException(CustomerFeedbackError.NotFound);
        var query = db.CustomerFeedbackMessages.AsNoTracking().AsNoCaching()
            .Where(x => scoped.Any(t => t.Id == x.FeedbackId)).OrderBy(x => x.Id);
        var messages = await LoadPageAsync(query, pageIndex, pageSize, ct);
        return new(feedback, messages);
    }

    /// <summary>Create a ticket with its first message atomically. A stable request key protects retries.</summary>
    public async Task<CustomerFeedback> CreateAsync(Customer customer, int storeId, Guid requestKey,
        string subject, CustomerFeedbackType type, int? orderId, string message, CancellationToken ct = default)
    {
        subject = CustomerFeedbackPolicy.Normalize(subject, CustomerFeedback.SubjectLimit);
        message = CustomerFeedbackPolicy.Normalize(message, CustomerFeedback.MessageLimit);
        if (requestKey == Guid.Empty || !Enum.IsDefined(type) || orderId is <= 0)
        {
            throw new CustomerFeedbackException(CustomerFeedbackError.InvalidInput);
        }

        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var scope = await ScopeAsync(db, customer, storeId, false, true, ct);
        var existing = await scope.AsNoTracking().AsNoCaching().SingleOrDefaultAsync(x => x.RequestKey == requestKey, ct);
        if (existing != null)
        {
            var first = await db.CustomerFeedbackMessages.AsNoTracking().AsNoCaching()
                .Where(x => x.FeedbackId == existing.Id).OrderBy(x => x.Id).FirstAsync(ct);
            if (existing.Subject != subject || existing.Type != type || existing.OrderId != orderId || first.Message != message)
            {
                throw new CustomerFeedbackException(CustomerFeedbackError.Conflict);
            }
            await tx.CommitAsync(ct);
            return existing;
        }
        if (orderId.HasValue && !await db.Orders.AsNoTracking().AsNoCaching().AnyAsync(x => x.Id == orderId.Value && !x.Deleted &&
                x.CustomerId == customer.Id && x.StoreId == storeId, ct))
        {
            throw new CustomerFeedbackException(CustomerFeedbackError.NotFound);
        }

        var now = DateTime.UtcNow;
        var feedback = new CustomerFeedback
        {
            CustomerId = customer.Id, StoreId = storeId, RequestKey = requestKey, OrderId = orderId,
            Subject = subject, Type = type, Status = CustomerFeedbackStatus.PendingAdmin,
            Revision = 1, CreatedOnUtc = now, UpdatedOnUtc = now
        };
        feedback.Messages.Add(new CustomerFeedbackMessage { SenderId = customer.Id, Message = message, CreatedOnUtc = now });
        db.CustomerFeedbacks.Add(feedback);
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (db.DataProvider.IsUniquenessViolationException(ex))
        {
            // A simultaneous request may win the unique key; replay the same key to recover.
            throw new CustomerFeedbackException(CustomerFeedbackError.Conflict);
        }
        return feedback;
    }

    /// <summary>Append a reply and change waiting state in one optimistic-concurrency protected save.</summary>
    public Task<CustomerFeedback> ReplyAsync(Customer actor, int storeId, bool staff, int id, int revision,
        string message, CancellationToken ct = default)
    {
        message = CustomerFeedbackPolicy.Normalize(message, CustomerFeedback.MessageLimit);
        return MutateAsync(actor, storeId, staff, id, revision, (db, feedback, now) =>
        {
            feedback.Status = CustomerFeedbackPolicy.AfterReply(feedback.Status, staff);
            db.CustomerFeedbackMessages.Add(new CustomerFeedbackMessage
            {
                FeedbackId = feedback.Id, SenderId = actor.Id, IsStaff = staff, Message = message, CreatedOnUtc = now
            });
            return true;
        }, ct);
    }

    /// <summary>Close or reopen a conversation. Both parties can perform these transitions.</summary>
    public Task<CustomerFeedback> SetClosedAsync(Customer actor, int storeId, bool staff, int id, int revision,
        bool closed, CancellationToken ct = default) =>
        MutateAsync(actor, storeId, staff, id, revision, (_, feedback, now) =>
        {
            if ((feedback.Status == CustomerFeedbackStatus.Closed) == closed)
            {
                return false;
            }
            feedback.Status = closed ? CustomerFeedbackStatus.Closed : CustomerFeedbackPolicy.AfterReopen(staff);
            feedback.ClosedOnUtc = closed ? now : null;
            return true;
        }, ct);

    private async Task<CustomerFeedback> MutateAsync(Customer actor, int storeId, bool staff, int id, int revision,
        Func<SmartDbContext, CustomerFeedback, DateTime, bool> change, CancellationToken ct)
    {
        if (revision <= 0)
        {
            throw new CustomerFeedbackException(CustomerFeedbackError.InvalidInput);
        }
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var scope = await ScopeAsync(db, actor, storeId, staff, true, ct);
        var feedback = await scope.SingleOrDefaultAsync(x => x.Id == id, ct) ??
            throw new CustomerFeedbackException(CustomerFeedbackError.NotFound);
        if (feedback.Revision != revision || revision == int.MaxValue)
        {
            throw new CustomerFeedbackException(CustomerFeedbackError.Conflict);
        }
        var now = DateTime.UtcNow;
        if (!change(db, feedback, now))
        {
            await tx.CommitAsync(ct);
            return feedback;
        }
        feedback.Revision++;
        feedback.UpdatedOnUtc = now;
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new CustomerFeedbackException(CustomerFeedbackError.Conflict);
        }
        return feedback;
    }

    private async Task<IQueryable<CustomerFeedback>> ScopeAsync(SmartDbContext db, Customer actor, int storeId,
        bool staff, bool write, CancellationToken ct)
    {
        if (actor == null || actor.Id <= 0 || storeId <= 0 ||
            !await db.Customers.AsNoTracking().AsNoCaching().AnyAsync(x => x.Id == actor.Id && x.Active && !x.Deleted && !x.IsSystemAccount, ct) ||
            !await db.Stores.AsNoTracking().AsNoCaching().AnyAsync(x => x.Id == storeId, ct))
        {
            throw new CustomerFeedbackException(CustomerFeedbackError.AccessDenied);
        }
        var query = db.CustomerFeedbacks.AsNoCaching().Where(x => x.StoreId == storeId);
        if (staff)
        {
            if (!await permissions.AuthorizeAsync(Permissions.Customer.Feedback.Read, actor) ||
                (write && !await permissions.AuthorizeAsync(Permissions.Customer.Feedback.Update, actor)))
            {
                throw new CustomerFeedbackException(CustomerFeedbackError.AccessDenied);
            }
            // Suppress soft-deleted customer conversations, including during anonymization.
            return query.Where(x => db.Customers.Any(c => c.Id == x.CustomerId && !c.Deleted));
        }
        if (!await permissions.AuthorizeAsync(Permissions.System.AccessShop, actor) ||
            !await CustomerNotificationQueries.EligibleCustomers(db).AsNoCaching().AnyAsync(x => x.Id == actor.Id, ct))
        {
            throw new CustomerFeedbackException(CustomerFeedbackError.AccessDenied);
        }
        return query.Where(x => x.CustomerId == actor.Id);
    }

    private static async Task<IPagedList<T>> LoadPageAsync<T>(IQueryable<T> query, int pageIndex, int pageSize, CancellationToken ct)
    {
        var page = await query.ToPagedList(pageIndex, pageSize).LoadAsync(cancelToken: ct);
        return page.ToList().ToPagedList(pageIndex, pageSize, page.TotalCount);
    }

    private static void ValidatePage(int pageIndex, int pageSize)
    {
        if (pageIndex < 0 || pageIndex >= 10000 || pageSize < 1 || pageSize > 100)
        {
            throw new CustomerFeedbackException(CustomerFeedbackError.InvalidInput);
        }
    }
}
