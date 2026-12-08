using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;

namespace BonakMarket.ERP.Services;

/// <summary>Explicit, source-bound sales commands for trusted server callers. No checkout or message consumer invokes these methods automatically.</summary>
public sealed class ErpSalesWriteService(ErpOperationRouter router, ErpProviderResolver providers, ErpOperationLock locks, ErpSalesWriteJournal journal, ErpNativeOrderGuard nativeOrders)
{
    /// <summary>Submit an order request or request plus invoice once, using its reference key as the correlation ID.</summary>
    public Task<ErpSalesWriteResult> CreateOrderAsync(string companyCode, string expectedSource, ErpOrderRequest request, bool withInvoice, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return WriteAsync(companyCode, expectedSource, "Orders", "CreateOrder", request.ReferenceKey,
            (p, c) => p.PrepareOrder(c, request, withInvoice), new { Request = request, WithInvoice = withInvoice }, ct, request);
    }

    /// <summary>Explicitly submit a paid native order as ActionType 1 after the caller verifies historical sale-unit and routing policy.</summary>
    public Task<ErpSalesWriteResult> CreateNativeOrderAsync(string companyCode, string expectedSource, int orderId, int storeId,
        ErpOrderRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return WriteAsync(companyCode, expectedSource, "Orders", "CreateOrder", request.ReferenceKey,
            (p, c) => p.PrepareOrder(c, request, false), new { Request = request, WithInvoice = false, OrderId = orderId, StoreId = storeId },
            ct, request, orderId, storeId);
    }

    /// <summary>Cancel an order once; correlation ID identifies the cancellation command, not the original order.</summary>
    public Task<ErpSalesWriteResult> CancelOrderAsync(string companyCode, string expectedSource, Guid correlationId, int? orderId, Guid? orderReferenceKey, CancellationToken ct)
        => WriteAsync(companyCode, expectedSource, "Orders", "CancelOrder", correlationId, (p, c) => p.PrepareCancel(c, orderId, orderReferenceKey), new { OrderId = orderId, OrderReferenceKey = orderReferenceKey }, ct);

    /// <summary>Create one receipt and settlement with a stable payment command ID.</summary>
    public Task<ErpSalesWriteResult> CreateReceiptAsync(string companyCode, string expectedSource, Guid correlationId, ErpReceiptRequest request, CancellationToken ct)
        => WriteAsync(companyCode, expectedSource, "Receipts", "CreateReceipt", correlationId, (p, c) => p.PrepareReceipt(c, request), request, ct);

    /// <summary>Settle an existing receipt; must not repeat a settlement already applied by CreateReceipt.</summary>
    public Task<ErpSalesWriteResult> SettleInvoiceAsync(string companyCode, string expectedSource, Guid correlationId, ErpSettlementRequest request, CancellationToken ct)
        => WriteAsync(companyCode, expectedSource, "Settlements", "SettleInvoice", correlationId, (p, c) => p.PrepareSettlement(c, request), request, ct);

    /// <summary>Register one distribution for a verified external document.</summary>
    public Task<ErpSalesWriteResult> CreateDistributionAsync(string companyCode, string expectedSource, Guid correlationId, ErpDistributionRequest request, CancellationToken ct)
        => WriteAsync(companyCode, expectedSource, "Distributions", "CreateDistribution", correlationId, (p, c) => p.PrepareDistribution(c, request), request, ct);

    /// <summary>Create an approved stock exit for a verified distribution.</summary>
    public Task<ErpSalesWriteResult> CreateStockExitAsync(string companyCode, string expectedSource, Guid correlationId, int distributionNumber, int centerCode, CancellationToken ct)
        => WriteAsync(companyCode, expectedSource, "Distributions", "CreateStockExit", correlationId, (p, c) => p.PrepareStockExit(c, distributionNumber, centerCode), new { DistributionNumber = distributionNumber, CenterCode = centerCode }, ct);

    /// <summary>Retrieve an ERP-calculated order preview from the configured source.</summary>
    public async Task<IReadOnlyList<ErpOrderPreviewLine>> PreviewOrderAsync(string companyCode, string expectedSource, ErpOrderRequest request, CancellationToken ct)
    {
        var (_, c) = await router.ResolveAsync(companyCode, "Orders", ct);
        EnsureSource(c, expectedSource);
        return await providers.Resolve<IErpSalesWriteProvider>(c.Provider).PreviewOrderAsync(c, request, ct);
    }

    /// <summary>Retrieve a bounded distribution exit report from the configured source.</summary>
    public async Task<IReadOnlyList<ErpDistributionExitLine>> GetDistributionExitFormAsync(string companyCode, string expectedSource, ErpDistributionExitQuery request, CancellationToken ct)
    {
        var (_, c) = await router.ResolveAsync(companyCode, "Distributions", ct);
        EnsureSource(c, expectedSource);
        return await providers.Resolve<IErpSalesWriteProvider>(c.Provider).GetDistributionExitFormAsync(c, request, ct);
    }

    private async Task<ErpSalesWriteResult> WriteAsync(string company, string expectedSource, string route, string operation,
        Guid correlationId, Func<IErpSalesWriteProvider, ErpConnection, Func<CancellationToken, Task<ErpSalesWriteResult>>> prepare,
        object requestEvidence, CancellationToken ct, ErpOrderRequest order = null, int? nativeOrderId = null, int? storeId = null)
    {
        journal.EnsureIndependentScope();
        var initial = await router.ResolveAsync(company, route, ct);
        EnsureSource(initial.Connection, expectedSource);
        await using var lease = await locks.AcquireAsync(ErpOperationLock.ProductsKey(initial.Route.CompanyCode), ct);
        var current = await router.ResolveAsync(company, route, ct);
        EnsureSource(current.Connection, expectedSource);
        if (initial.Route.Revision != current.Route.Revision || initial.Connection.Id != current.Connection.Id ||
            initial.Connection.ConfigurationVersion != current.Connection.ConfigurationVersion)
            throw new ErpIntegrationException("operation_connection_mismatch");

        // Validate configuration and build the fixed endpoint/body before recording durable intent.
        var provider = providers.Resolve<IErpSalesWriteProvider>(current.Connection.Provider);
        var submit = prepare(provider, current.Connection);
        if (nativeOrderId.HasValue)
            await nativeOrders.ValidateAsync(current.Connection, nativeOrderId.Value, storeId.Value, order, ct);
        var evidence = ErpSalesEvidencePolicy.Create(current.Connection, operation, correlationId, requestEvidence, order, nativeOrderId, storeId);
        return await journal.ExecuteAsync(current.Connection, evidence, submit, ct);
    }

    private static void EnsureSource(ErpConnection c, string expectedSource)
    {
        if (string.IsNullOrWhiteSpace(expectedSource) || !string.Equals(c.SourceCode, expectedSource, StringComparison.Ordinal))
            throw new ErpIntegrationException("sales_source_mismatch");
    }
}
