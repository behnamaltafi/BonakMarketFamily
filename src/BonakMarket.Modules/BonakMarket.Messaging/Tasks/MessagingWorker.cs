using Autofac;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BonakMarket.Core.Configuration;
using BonakMarket.Engine;
using BonakMarket.Messaging.Configuration;
using BonakMarket.Messaging.Services;
using BonakMarket.Threading;

namespace BonakMarket.Messaging.Tasks;

internal sealed class MessagingWorker(
    IApplicationContext appContext,
    ILifetimeScopeAccessor scopeAccessor,
    MessagingReadiness readiness,
    MessageRetryPolicy retryPolicy) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await readiness.WaitAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            int delay = 5;
            try
            {
                if (!appContext.IsInstalled || !appContext.ModuleCatalog.HasModule("BonakMarket.Messaging"))
                {
                    return;
                }

                var options = await InScopeAsync((scope, _) => Task.FromResult(
                    ProcessingOptions.From(scope.Resolve<ISettingFactory>().LoadSettings<MessagingSettings>(0))),
                    stoppingToken);
                delay = options.PollSeconds;
                await TickAsync(options, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Never include exception messages or payloads in operational logs.
                appContext.Logger.LogWarning("Messaging worker tick failed: {ErrorType}", ex.GetType().Name);
            }

            await Task.Delay(TimeSpan.FromSeconds(delay), stoppingToken);
        }
    }

    private async Task TickAsync(ProcessingOptions options, CancellationToken ct)
    {
        if (options.OutboxEnabled)
        {
            await InScopeAsync(async (scope, token) =>
            {
                await scope.Resolve<MessageClaimStore>().RecoverExhaustedAsync(false, options.AutomaticRetry, token);
                return true;
            }, ct);
        }

        if (options.InboxEnabled)
        {
            await InScopeAsync(async (scope, token) =>
            {
                await scope.Resolve<MessageClaimStore>().RecoverExhaustedAsync(true, options.AutomaticRetry, token);
                return true;
            }, ct);
        }

        int outboxBudget = options.OutboxBatchSize;
        int inboxBudget = options.InboxBatchSize;
        var lanes = Enumerable.Range(0, options.Concurrency).Select(RunLaneAsync).ToArray();
        await Task.WhenAll(lanes);

        async Task RunLaneAsync(int lane)
        {
            bool outbox = options.OutboxEnabled;
            bool inbox = options.InboxEnabled;
            bool preferInbox = lane % 2 != 0;

            while ((outbox || inbox) && !ct.IsCancellationRequested)
            {
                bool consumeInbox = inbox && (!outbox || preferInbox);
                preferInbox = !consumeInbox;
                int remaining = consumeInbox
                    ? Interlocked.Decrement(ref inboxBudget)
                    : Interlocked.Decrement(ref outboxBudget);

                bool found = remaining >= 0 && await RunOneAsync(consumeInbox, options, ct);
                if (!found)
                {
                    if (consumeInbox)
                    {
                        inbox = false;
                    }
                    else
                    {
                        outbox = false;
                    }
                }
            }
        }
    }

    private async Task<bool> RunOneAsync(bool inbox, ProcessingOptions options, CancellationToken stoppingToken)
    {
        var claim = await InScopeAsync((scope, ct) =>
        {
            var store = scope.Resolve<MessageClaimStore>();
            return inbox ? store.ClaimInboxAsync(options, ct) : store.ClaimOutboxAsync(options, ct);
        }, stoppingToken);

        if (claim == null)
        {
            return false;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));

        try
        {
            await InScopeAsync((scope, ct) => inbox
                ? scope.Resolve<InboxProcessor>().ProcessAsync(claim, options, ct)
                : scope.Resolve<OutboxDispatcher>().DispatchAsync(claim, options, ct), timeout.Token);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Do not change state after shutdown. The lease will expire and
            // another instance can recover the claim.
            throw;
        }
        catch (Exception ex)
        {
            if (stoppingToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(stoppingToken);
            }

            var decision = retryPolicy.Decide(ex, claim, options.AutomaticRetry, DateTime.UtcNow);
            await InScopeAsync((scope, ct) =>
            {
                var store = scope.Resolve<MessageClaimStore>();
                return inbox ? store.FailInboxAsync(claim, decision, ct)
                    : store.FailOutboxAsync(claim, decision, ct);
            }, stoppingToken);

            appContext.Logger.LogWarning(
                "Messaging attempt failed. Inbox: {Inbox}; row: {RowId}; attempt: {Attempt}; code: {Code}",
                inbox, claim.Id, claim.AttemptCount, decision.Code);
        }

        return true;
    }

    // BonakMarket's native ContextState uses a shared mutable AsyncLocal holder.
    // Suppress inherited context before scheduling each independent operation,
    // then install its own native scope. This also keeps db hooks and handler DI
    // on the same scoped SmartDbContext.
    private Task<T> InScopeAsync<T>(Func<ILifetimeScope, CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(async () =>
            {
                ContextState.StartAsyncFlow();
                await using var scope = scopeAccessor.CreateLifetimeScope();
                scopeAccessor.LifetimeScope = scope;
                return await operation(scope, ct);
            }, ct);
        }
    }
}
