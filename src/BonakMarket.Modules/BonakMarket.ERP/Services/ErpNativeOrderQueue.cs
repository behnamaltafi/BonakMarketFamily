using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;

namespace BonakMarket.ERP.Services;

/// <summary>Explicitly stage a paid native order and dispatch it outside the checkout and inbox transactions.</summary>
public sealed class ErpNativeOrderQueue(SmartDbContext db, ErpOperationRouter router, ErpProviderResolver providers,
    ErpOperationLock locks, ErpNativeOrderGuard nativeOrders, ErpSalesWriteJournal journal, ErpPaymentAutomation automation = null)
{
    /// <summary>Build a local request preview, with no external HTTP or durable reservation.</summary>
    public async Task<ErpNativeOrderPreview> PrepareAsync(string companyCode, string sourceCode, int orderId, int storeId, DateOnly orderDate, CancellationToken ct)
    {
        journal.EnsureIndependentScope();
        var initial = await router.ResolveAsync(companyCode, "Orders", ct);
        await using var lease = await locks.AcquireAsync(ErpOperationLock.ProductsKey(initial.Route.CompanyCode), ct);
        var current = await router.ResolveAsync(companyCode, "Orders", ct);
        var (request, evidence) = await PrepareCoreAsync(initial, current, sourceCode, orderId, storeId, orderDate, ct);
        if (await db.Set<ErpSyncRun>().AsNoTracking().AnyAsync(x => x.Operation == "CreateOrder" && x.CorrelationId == request.ReferenceKey, ct))
            throw new ErpIntegrationException("sales_write_already_attempted");
        return new(request, PreviewFingerprint(evidence));
    }

    /// <summary>Reserve one native order GUID for scheduled request-only submission, without sending HTTP.</summary>
    public Task EnqueueAsync(string companyCode, string sourceCode, int orderId, int storeId, DateOnly orderDate, CancellationToken ct)
        => EnqueueAsync(companyCode, sourceCode, orderId, storeId, orderDate, null, ct);

    /// <summary>Reserve a native order only if the optional reviewed preview fingerprint still matches.</summary>
    public async Task EnqueueAsync(string companyCode, string sourceCode, int orderId, int storeId, DateOnly orderDate,
        string expectedFingerprint, CancellationToken ct)
    {
        journal.EnsureIndependentScope();
        var initial = await router.ResolveAsync(companyCode, "Orders", ct);
        await using var lease = await locks.AcquireAsync(ErpOperationLock.ProductsKey(initial.Route.CompanyCode), ct);
        var current = await router.ResolveAsync(companyCode, "Orders", ct);
        var (_, evidence) = await PrepareCoreAsync(initial, current, sourceCode, orderId, storeId, orderDate, ct);
        if (expectedFingerprint != null && !string.Equals(expectedFingerprint, PreviewFingerprint(evidence), StringComparison.Ordinal))
            throw new ErpIntegrationException("queued_order_preview_changed");
        await journal.EnqueueAsync(current.Connection, evidence, ct);
    }

    private async Task<(ErpOrderRequest Request, ErpSalesWriteEvidence Evidence)> PrepareCoreAsync(
        (ErpOperationConfiguration Route, ErpConnection Connection) initial,
        (ErpOperationConfiguration Route, ErpConnection Connection) current,
        string sourceCode, int orderId, int storeId, DateOnly orderDate, CancellationToken ct)
    {
        if (current.Connection.SourceCode != sourceCode || current.Connection.Id != initial.Connection.Id ||
            current.Connection.ConfigurationVersion != initial.Connection.ConfigurationVersion ||
            current.Route.Revision != initial.Route.Revision)
            throw new ErpIntegrationException("sales_source_mismatch");

        // The authorized caller has verified historical sale units and the business date.
        var request = await nativeOrders.BuildAsync(current.Connection, orderId, storeId, orderDate, ct);
        var provider = providers.Resolve<IErpSalesWriteProvider>(current.Connection.Provider);
        _ = provider.PrepareOrder(current.Connection, request, false);
        var evidence = ErpSalesEvidencePolicy.Create(current.Connection, "CreateOrder", request.ReferenceKey,
            request, request, orderId, storeId) with
        {
            Dispatch = new(orderDate, current.Connection.Id, current.Connection.ConfigurationVersion, current.Route.Revision)
        };
        return (request, evidence);
    }

    // The local inbox transaction owns commit; no session lock or HTTP is taken here.
    internal async Task<ErpSalesWriteEvidence> PreparePaymentAsync(
        (ErpOperationConfiguration Route, ErpConnection Connection) route,
        string sourceCode, int orderId, int storeId, ErpAppliedPaymentEvidence payment, CancellationToken ct)
    {
        var (request, evidence) = await PrepareCoreAsync(route, route, sourceCode, orderId, storeId, payment.BusinessDate, ct);
        if (request.ReferenceKey != payment.OrderGuid)
            throw new ErpIntegrationException("erp_payment_identity_mismatch");
        return evidence with { Payment = payment };
    }

    internal static string PreviewFingerprint(ErpSalesWriteEvidence evidence)
        => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(evidence)));

    /// <summary>Process a queued order once. Uncertain POST outcomes remain non-replayable.</summary>
    internal async Task DispatchAsync(int runId, CancellationToken ct)
    {
        journal.EnsureIndependentScope();
        var target = await (from run in db.Set<ErpSyncRun>().AsNoTracking()
                            join connection in db.Set<ErpConnection>().AsNoTracking() on run.ConnectionId equals connection.Id
                            where run.Id == runId && run.Operation == "CreateOrder" && run.Status == "Queued"
                            select new { connection.CompanyCode, connection.SourceCode, run.CorrelationId }).SingleOrDefaultAsync(ct);
        if (target == null)
            return;

        await using var lease = await locks.AcquireAsync(ErpOperationLock.ProductsKey(target.CompanyCode), ct);
        if (!await db.Set<ErpSyncRun>().AsNoTracking().AnyAsync(x => x.Id == runId && x.Status == "Queued", ct))
            return;

        try
        {
            if (!target.CorrelationId.HasValue)
                throw new ErpIntegrationException("invalid_sales_evidence");
            var saved = await journal.GetEvidenceAsync(target.CompanyCode, target.SourceCode, "CreateOrder", target.CorrelationId.Value, ct);
            if (saved.Status.Status != "Queued")
                return;

            var evidence = saved.Evidence;
            var dispatch = evidence.Dispatch;
            if (dispatch == null || evidence.LocalOrderId is not > 0 || evidence.StoreId is not > 0)
                throw new ErpIntegrationException("invalid_sales_evidence");
            var current = await router.ResolveAsync(target.CompanyCode, "Orders", ct);
            if (current.Connection.SourceCode != evidence.SourceCode || current.Connection.Id != dispatch.ConnectionId ||
                current.Connection.ConfigurationVersion != dispatch.ConfigurationVersion || current.Route.Revision != dispatch.RouteRevision)
                throw new ErpIntegrationException("queued_order_configuration_changed");

            if (evidence.Payment != null)
            {
                if (automation == null)
                    throw new ErpIntegrationException("erp_payment_policy_unverified");
                await automation.RevalidateAsync(evidence, ct);
            }

            var request = await nativeOrders.BuildAsync(current.Connection, evidence.LocalOrderId.Value, evidence.StoreId.Value, dispatch.OrderDate, ct);
            var rebuilt = ErpSalesEvidencePolicy.Create(current.Connection, "CreateOrder", request.ReferenceKey,
                request, request, evidence.LocalOrderId, evidence.StoreId);
            if (rebuilt.CorrelationId != evidence.CorrelationId || rebuilt.RequestFingerprint != evidence.RequestFingerprint ||
                rebuilt.ExternalCustomerId != evidence.ExternalCustomerId || !rebuilt.ExpectedQuantities.SequenceEqual(evidence.ExpectedQuantities))
                throw new ErpIntegrationException("queued_order_changed");

            var submit = providers.Resolve<IErpSalesWriteProvider>(current.Connection.Provider).PrepareOrder(current.Connection, request, false);
            await journal.SubmitQueuedAsync(runId, evidence, submit, ct);
        }
        catch (ErpIntegrationException ex) when (ex.Code != "operation_already_running")
        {
            // Only pre-submission rows can be closed here. The write journal owns Pending and later states.
            await db.Set<ErpSyncRun>().Where(x => x.Id == runId && x.Operation == "CreateOrder" && x.Status == "Queued")
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "BlockedBeforeSubmit")
                    .SetProperty(x => x.ErrorCode, ex.Code)
                    .SetProperty(x => x.FinishedUtc, (DateTime?)DateTime.UtcNow), ct);
            throw;
        }
    }

    /// <summary>Withdraw a request which has not acquired durable submission intent. Never cancels an external order.</summary>
    public async Task WithdrawAsync(string companyCode, string sourceCode, Guid correlationId, int orderId, int storeId, CancellationToken ct)
    {
        journal.EnsureIndependentScope();
        await using var lease = await locks.AcquireAsync(ErpOperationLock.ProductsKey(companyCode), ct);
        var saved = await journal.GetEvidenceAsync(companyCode, sourceCode, "CreateOrder", correlationId, ct);
        if (saved.Status.Status != "Queued" || saved.Evidence.Dispatch == null ||
            saved.Evidence.LocalOrderId != orderId || saved.Evidence.StoreId != storeId)
            throw new ErpIntegrationException("queued_order_not_withdrawable");
        var affected = await db.Set<ErpSyncRun>().Where(x => x.Operation == "CreateOrder" && x.Status == "Queued" &&
            x.CorrelationId == correlationId && x.ConnectionId == saved.Evidence.Dispatch.ConnectionId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Withdrawn")
                .SetProperty(x => x.FinishedUtc, (DateTime?)DateTime.UtcNow), ct);
        if (affected != 1)
            throw new ErpIntegrationException("queued_order_not_withdrawable");
    }
}
