using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Infrastructure;

namespace BonakMarket.ERP.Services;

/// <summary>Read-only verification of reported order IDs. Never infers an unknown submission from a similar order.</summary>
public sealed class ErpOrderReconciliationService(ErpOperationRouter router, ErpProviderResolver providers,
    ErpOperationLock locks, ErpSalesWriteJournal journal)
{
    /// <summary>Verify a reported request-only order and record invoices observed through its exact order IDs.</summary>
    public async Task<ErpSalesEvidenceResult> ReconcileAsync(string companyCode, string sourceCode, Guid correlationId, CancellationToken ct)
    {
        journal.EnsureIndependentScope();
        var initial = await router.ResolveAsync(companyCode, "Orders", ct);
        await using var lease = await locks.AcquireAsync(ErpOperationLock.ProductsKey(initial.Route.CompanyCode), ct);
        var orders = await router.ResolveAsync(companyCode, "Orders", ct);
        var invoices = await router.ResolveAsync(companyCode, "Invoices", ct);
        if (string.IsNullOrWhiteSpace(sourceCode) || orders.Connection.SourceCode != sourceCode ||
            invoices.Connection.SourceCode != sourceCode || orders.Route.Revision != initial.Route.Revision ||
            orders.Connection.ConfigurationVersion != initial.Connection.ConfigurationVersion)
            throw new ErpIntegrationException("sales_source_mismatch");

        var saved = await journal.GetEvidenceAsync(orders.Connection.CompanyCode, sourceCode, "CreateOrder", correlationId, ct);
        if (saved.Status.Status is not ("ReportedSuccess" or "Reconciled") || saved.Evidence.Documents.Count is < 1 or > 100)
            throw new ErpIntegrationException("order_readback_evidence_required");

        var known = ErpSalesEvidencePolicy.OrderDocuments(saved.Evidence.Documents);
        var orderProvider = providers.Resolve<IErpSalesProvider>(orders.Connection.Provider);
        var invoiceProvider = providers.Resolve<IErpSalesProvider>(invoices.Connection.Provider);
        var items = new List<ErpOrderItem>();
        var observed = new List<ErpObservedInvoice>();
        foreach (var id in known.Keys)
        {
            // Request-only orders may split by warehouse. Read every page of every returned ID.
            items.AddRange(await ReadAllAsync((skip, take) =>
                orderProvider.GetOrdersAsync(orders.Connection, skip, take, id, ct), ct));
            var rows = await ReadAllAsync((skip, take) =>
                invoiceProvider.GetInvoicesAsync(invoices.Connection, skip, take, id, ct), ct);
            if (rows.Any(x => x.Id <= 0 || x.Number <= 0 || x.CustomerId != saved.Evidence.ExternalCustomerId || x.OrderId != id))
                throw new ErpIntegrationException("invoice_readback_mismatch");
            observed.AddRange(rows.Select(x => new ErpObservedInvoice(x.Id, x.Number, id)));
            if (items.Count > 10000 || observed.Count > 10000)
                throw new ErpIntegrationException("order_readback_limit");
        }

        ErpSalesEvidencePolicy.VerifyOrders(saved.Evidence, items);
        if (observed.Select(x => x.Id).Distinct().Count() != observed.Count)
            throw new ErpIntegrationException("invoice_readback_mismatch");
        await journal.SaveVerifiedAsync(saved.Evidence, observed.OrderBy(x => x.Id).ToArray(), ct);
        return await journal.GetEvidenceAsync(orders.Connection.CompanyCode, sourceCode, "CreateOrder", correlationId, ct);
    }

    internal static async Task<IReadOnlyList<T>> ReadAllAsync<T>(Func<int, int, Task<ErpPage<T>>> read, CancellationToken ct)
    {
        const int pageSize = 100;
        var rows = new List<T>();
        for (int skip = 0; skip < 1000; skip += pageSize)
        {
            ct.ThrowIfCancellationRequested();
            var page = await read(skip, pageSize);
            rows.AddRange(page.Items);
            if (page.Items.Count < pageSize)
                return rows;
        }
        throw new ErpIntegrationException("order_readback_limit");
    }
}
