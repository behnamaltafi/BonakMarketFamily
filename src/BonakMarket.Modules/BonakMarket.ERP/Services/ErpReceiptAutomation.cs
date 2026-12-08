using System.Globalization;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;

namespace BonakMarket.ERP.Services;

/// <summary>Queues and submits one full deposit/settlement after independent order and invoice verification.</summary>
public sealed class ErpReceiptAutomation(SmartDbContext db, ErpOperationRouter router, ErpProviderResolver providers,
    ErpOperationLock locks, ErpSalesWriteJournal journal, ErpPaymentAutomation payments, ErpNativeOrderGuard nativeOrders)
{
    internal async Task StageAsync(ErpPaymentAutomationSettings policy, ErpSalesWriteEvidence order,
        ErpConnection orderConnection, CancellationToken ct)
    {
        if (!policy.EnableReceipt)
            return;

        var route = await router.ResolveAsync(order.CompanyCode, "Receipts", ct);
        EnsureConnection(route.Connection, orderConnection.Id, orderConnection.ConfigurationVersion, order.SourceCode);
        // Verify all required read routes before committing the paired intent.
        foreach (var operation in new[] { "Invoices", "InvoiceDetails", "Settlements" })
        {
            var read = await router.ResolveAsync(order.CompanyCode, operation, ct);
            EnsureConnection(read.Connection, orderConnection.Id, orderConnection.ConfigurationVersion, order.SourceCode);
        }

        var payment = order.Payment;
        var amount = ErpReceiptAutomationPolicy.ConvertAmount(payment.AmountRial, policy.ReceiptCurrencyCode);
        // Validate the configured provider flags, currency and bank identity without any HTTP.
        // Invoice ID 1 is only a validation placeholder; the real invoice is determined later.
        var reference = "BM-P-" + order.LocalOrderId.Value.ToString(CultureInfo.InvariantCulture);
        var provider = providers.Resolve<IErpSalesWriteProvider>(route.Connection.Provider);
        _ = provider.PrepareReceipt(route.Connection, new ErpReceiptRequest(reference, payment.BusinessDate, 1,
            policy.BankAccountId.Value, amount, policy.ReceiptCurrencyCode));
        var evidence = ErpSalesEvidencePolicy.Create(route.Connection, "CreateReceipt", payment.PaymentId,
            new { payment, order.RequestFingerprint, policy.BankAccountId, policy.ReceiptCurrencyCode }, null,
            order.LocalOrderId, order.StoreId) with
        {
            Payment = payment,
            ExternalCustomerId = order.ExternalCustomerId,
            ExpectedQuantities = order.ExpectedQuantities,
            Dispatch = new(payment.BusinessDate, route.Connection.Id, route.Connection.ConfigurationVersion, route.Route.Revision)
        };
        await journal.ReserveInTransactionAsync(route.Connection, evidence, "AwaitingInvoice", true, ct);
    }

    internal async Task ProcessAsync(int runId, CancellationToken ct)
    {
        journal.EnsureIndependentScope();
        var target = await (from run in db.Set<ErpSyncRun>().AsNoTracking()
                            join connection in db.Set<ErpConnection>().AsNoTracking() on run.ConnectionId equals connection.Id
                            where run.Id == runId && run.Operation == "CreateReceipt" &&
                                (run.Status == "AwaitingInvoice" || run.Status == "ReceiptReported")
                            select new { run.Status, run.CorrelationId, run.StartedUtc, run.FinishedUtc,
                                connection.CompanyCode, connection.SourceCode }).SingleOrDefaultAsync(ct);
        if (target == null)
            return;

        await using var lease = await locks.AcquireAsync(ErpOperationLock.ProductsKey(target.CompanyCode), ct);
        if (!await db.Set<ErpSyncRun>().AsNoTracking().AnyAsync(x => x.Id == runId && x.Status == target.Status, ct))
            return;

        var reported = target.Status == "ReceiptReported";
        try
        {
            var since = reported ? target.FinishedUtc ?? target.StartedUtc : target.StartedUtc;
            if (since < DateTime.UtcNow.AddDays(-7))
            {
                await WaitAsync(runId, target.Status, since, ct);
                return;
            }
            if (!target.CorrelationId.HasValue)
                throw new ErpIntegrationException("erp_receipt_evidence_missing");
            var saved = await journal.GetEvidenceAsync(target.CompanyCode, target.SourceCode, "CreateReceipt", target.CorrelationId.Value, ct);
            var evidence = saved.Evidence;
            var dispatch = evidence.Dispatch;
            if (saved.Status.Status != target.Status || dispatch == null || evidence.Payment == null)
                throw new ErpIntegrationException("erp_receipt_evidence_missing");

            var policy = await payments.RevalidateAsync(evidence, ct);
            if (!policy.EnableReceipt)
                throw new ErpIntegrationException("erp_receipt_policy_unverified");
            var receiptRoute = await router.ResolveAsync(target.CompanyCode, "Receipts", ct);
            EnsureConnection(receiptRoute.Connection, dispatch.ConnectionId, dispatch.ConfigurationVersion, evidence.SourceCode);
            if (receiptRoute.Route.Revision != dispatch.RouteRevision)
                throw new ErpIntegrationException("erp_receipt_route_changed");
            var orderRoute = await router.ResolveAsync(target.CompanyCode, "Orders", ct);
            var invoiceRoute = await router.ResolveAsync(target.CompanyCode, "Invoices", ct);
            var detailRoute = await router.ResolveAsync(target.CompanyCode, "InvoiceDetails", ct);
            var settlementRoute = await router.ResolveAsync(target.CompanyCode, "Settlements", ct);
            foreach (var route in new[] { orderRoute, invoiceRoute, detailRoute, settlementRoute })
                EnsureConnection(route.Connection, dispatch.ConnectionId, dispatch.ConfigurationVersion, evidence.SourceCode);

            var order = await journal.GetEvidenceAsync(target.CompanyCode, evidence.SourceCode, "CreateOrder", evidence.Payment.OrderGuid, ct);
            if (order.Evidence.Payment != evidence.Payment || order.Evidence.LocalOrderId != evidence.LocalOrderId ||
                order.Evidence.StoreId != evidence.StoreId || order.Evidence.ExternalCustomerId != evidence.ExternalCustomerId ||
                !order.Evidence.ExpectedQuantities.SequenceEqual(evidence.ExpectedQuantities))
                throw new ErpIntegrationException("erp_receipt_order_evidence_mismatch");
            if (!reported && order.Status.Status == "Queued")
            {
                await WaitAsync(runId, target.Status, target.StartedUtc, ct);
                return;
            }
            if (order.Status.Status is not ("ReportedSuccess" or "Reconciled"))
                throw new ErpIntegrationException("erp_receipt_order_not_verified");

            await ValidateOrderSnapshotAsync(orderRoute.Connection, order.Evidence, ct);
            var known = ErpSalesEvidencePolicy.OrderDocuments(order.Evidence.Documents);
            // Split invoices, partial receipts and freight adjustments are deliberately not inferred.
            if (known.Count != 1)
                throw new ErpIntegrationException("erp_receipt_split_order_requires_review");
            var externalOrderId = known.Keys.Single();
            var orderProvider = providers.Resolve<IErpSalesProvider>(orderRoute.Connection.Provider);
            var invoiceProvider = providers.Resolve<IErpSalesProvider>(invoiceRoute.Connection.Provider);
            var detailProvider = providers.Resolve<IErpSalesProvider>(detailRoute.Connection.Provider);
            var settlementProvider = providers.Resolve<IErpSalesProvider>(settlementRoute.Connection.Provider);
            var orderItems = await ErpOrderReconciliationService.ReadAllAsync((skip, take) =>
                orderProvider.GetOrdersAsync(orderRoute.Connection, skip, take, externalOrderId, ct), ct);
            if (orderItems.Count == 0 && !reported)
            {
                await WaitAsync(runId, target.Status, target.StartedUtc, ct);
                return;
            }
            ErpSalesEvidencePolicy.VerifyOrders(order.Evidence, orderItems);
            var invoices = await ErpOrderReconciliationService.ReadAllAsync((skip, take) =>
                invoiceProvider.GetInvoicesAsync(invoiceRoute.Connection, skip, take, externalOrderId, ct), ct);
            if (invoices.Count == 0 && !reported)
            {
                await WaitAsync(runId, target.Status, target.StartedUtc, ct);
                return;
            }
            if (invoices.Count != 1)
                throw new ErpIntegrationException("erp_receipt_single_invoice_required");
            var invoice = invoices[0];
            if (invoice.Id <= 0 || invoice.Number <= 0 || invoice.OrderId != externalOrderId ||
                invoice.CustomerId != evidence.ExternalCustomerId)
                throw new ErpIntegrationException("erp_invoice_identity_mismatch");
            var settlements = await ErpOrderReconciliationService.ReadAllAsync((skip, take) =>
                settlementProvider.GetSettlementsAsync(settlementRoute.Connection, skip, take, invoice.Id, ct), ct);
            var amount = ErpReceiptAutomationPolicy.ConvertAmount(evidence.Payment.AmountRial, policy.ReceiptCurrencyCode);
            if (reported)
            {
                if (evidence.Receipt == null || evidence.Receipt.InvoiceId != invoice.Id ||
                    evidence.Receipt.InvoiceNumber != invoice.Number || evidence.Receipt.Amount != amount ||
                    evidence.Receipt.BankAccountId != policy.BankAccountId || evidence.Receipt.CurrencyCode != policy.ReceiptCurrencyCode)
                    throw new ErpIntegrationException("erp_receipt_evidence_mismatch");
                var document = ErpReceiptAutomationPolicy.ReceiptDocument(evidence.Documents);
                var receipts = await ErpOrderReconciliationService.ReadAllAsync((skip, take) =>
                    providers.Resolve<IErpSalesProvider>(receiptRoute.Connection.Provider)
                        .GetReceiptsAsync(receiptRoute.Connection, skip, take, document.Id, ct), ct);
                if (receipts.Count == 0 || settlements.Count == 0 || invoice.SettledAmount == 0m)
                {
                    await WaitAsync(runId, target.Status, target.FinishedUtc ?? target.StartedUtc, ct);
                    return;
                }
                ErpReceiptAutomationPolicy.VerifyReceipt(evidence, receipts, settlements, invoice);
                await journal.SaveReceiptVerifiedAsync(runId, evidence, ct);
                return;
            }

            var lines = await ErpOrderReconciliationService.ReadAllAsync((skip, take) =>
                detailProvider.GetInvoiceDetailsAsync(detailRoute.Connection, skip, take, invoice.Id, ct), ct);
            if (lines.Count == 0)
            {
                await WaitAsync(runId, target.Status, target.StartedUtc, ct);
                return;
            }
            ErpReceiptAutomationPolicy.ValidateInvoice(evidence, invoice, externalOrderId, lines, settlements, amount);
            var reference = "BM-P-" + evidence.LocalOrderId.Value.ToString(CultureInfo.InvariantCulture);
            var plan = new ErpReceiptDispatchEvidence(invoice.Id, invoice.Number, policy.BankAccountId.Value,
                amount, policy.ReceiptCurrencyCode, reference);
            var request = new ErpReceiptRequest(reference, dispatch.OrderDate, invoice.Id, plan.BankAccountId, amount, plan.CurrencyCode);
            var submit = providers.Resolve<IErpSalesWriteProvider>(receiptRoute.Connection.Provider).PrepareReceipt(receiptRoute.Connection, request);

            // Revalidate local money immediately before the durable submission transition.
            await payments.RevalidateAsync(evidence, ct);
            await ValidateOrderSnapshotAsync(orderRoute.Connection, order.Evidence, ct);
            await journal.SubmitReceiptAsync(runId, evidence, plan, submit, ct);
        }
        catch (ErpIntegrationException ex) when (ex.Code != "operation_already_running")
        {
            // Read/transport unavailability can be retried before submission or during read-back.
            // Any attempted POST belongs exclusively to the journal and is never replayed here.
            if (ErpCustomerRetryPolicy.IsTransient(ex.Code))
            {
                await WaitAsync(runId, target.Status, reported ? target.FinishedUtc ?? target.StartedUtc : target.StartedUtc, ct);
                return;
            }
            await db.Set<ErpSyncRun>().Where(x => x.Id == runId && x.Status == target.Status)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, reported ? "ReviewRequired" : "BlockedBeforeSubmit")
                    .SetProperty(x => x.ErrorCode, ex.Code)
                    .SetProperty(x => x.FinishedUtc, (DateTime?)DateTime.UtcNow), ct);
            throw;
        }
    }

    private async Task ValidateOrderSnapshotAsync(ErpConnection connection, ErpSalesWriteEvidence evidence, CancellationToken ct)
    {
        if (evidence.Payment == null || evidence.Dispatch == null || evidence.LocalOrderId is not > 0 || evidence.StoreId is not > 0 ||
            evidence.Dispatch.ConnectionId != connection.Id || evidence.Dispatch.ConfigurationVersion != connection.ConfigurationVersion)
            throw new ErpIntegrationException("erp_receipt_order_evidence_mismatch");

        var request = await nativeOrders.BuildAsync(connection, evidence.LocalOrderId.Value, evidence.StoreId.Value,
            evidence.Dispatch.OrderDate, ct);
        var rebuilt = ErpSalesEvidencePolicy.Create(connection, "CreateOrder", request.ReferenceKey, request, request,
            evidence.LocalOrderId, evidence.StoreId);
        if (rebuilt.CorrelationId != evidence.CorrelationId || rebuilt.RequestFingerprint != evidence.RequestFingerprint ||
            !rebuilt.ExpectedQuantities.SequenceEqual(evidence.ExpectedQuantities))
            throw new ErpIntegrationException("erp_receipt_order_evidence_mismatch");
    }

    private async Task WaitAsync(int runId, string status, DateTime sinceUtc, CancellationToken ct)
    {
        if (sinceUtc < DateTime.UtcNow.AddDays(-7))
        {
            await db.Set<ErpSyncRun>().Where(x => x.Id == runId && x.Status == status)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, status == "ReceiptReported" ? "ReviewRequired" : "BlockedBeforeSubmit")
                    .SetProperty(x => x.ErrorCode, "erp_receipt_verification_expired")
                    .SetProperty(x => x.FinishedUtc, (DateTime?)DateTime.UtcNow), ct);
            return;
        }

        // Reuse attempt count only for fair polling; it never counts or authorizes another POST.
        await db.Set<ErpSyncRun>().Where(x => x.Id == runId && x.Status == status)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.AttemptNumber, x => (x.AttemptNumber ?? 0) + 1), ct);
    }

    private static void EnsureConnection(ErpConnection connection, int connectionId, Guid version, string source)
    {
        if (connection.Id != connectionId || connection.ConfigurationVersion != version || connection.SourceCode != source)
            throw new ErpIntegrationException("erp_receipt_source_mismatch");
    }
}
