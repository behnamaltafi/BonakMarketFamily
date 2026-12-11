using BonakMarket.ERP.Contracts;

namespace BonakMarket.ERP.Services;

/// <summary>Trusted server-side company-routed sales reads. Not a public customer API.</summary>
public sealed class ErpSalesService(ErpOperationRouter router, ErpProviderResolver providers)
{
    /// <summary>Read orders from the configured company route.</summary>
    public async Task<ErpPage<ErpOrderItem>> GetOrdersAsync(string companyCode, int skip, int take, int? orderId, CancellationToken ct)
    {
        var (_, c) = await router.ResolveAsync(companyCode, "Orders", ct);
        return await providers.Resolve<IErpSalesProvider>(c.Provider).GetOrdersAsync(c, skip, take, orderId, ct);
    }

    /// <summary>Read invoices from the configured company route.</summary>
    public async Task<ErpPage<ErpInvoice>> GetInvoicesAsync(string companyCode, int skip, int take, int? orderId, CancellationToken ct)
    {
        var (_, c) = await router.ResolveAsync(companyCode, "Invoices", ct);
        return await providers.Resolve<IErpSalesProvider>(c.Provider).GetInvoicesAsync(c, skip, take, orderId, ct);
    }

    /// <summary>Read invoicedetails from the configured company route.</summary>
    public async Task<ErpPage<ErpInvoiceLine>> GetInvoiceDetailsAsync(string companyCode, int skip, int take, int? invoiceId, CancellationToken ct)
    {
        var (_, c) = await router.ResolveAsync(companyCode, "InvoiceDetails", ct);
        return await providers.Resolve<IErpSalesProvider>(c.Provider).GetInvoiceDetailsAsync(c, skip, take, invoiceId, ct);
    }

    /// <summary>Read returnedinvoices from the configured company route.</summary>
    public async Task<ErpPage<ErpReturnLine>> GetReturnedInvoicesAsync(string companyCode, int skip, int take, int? invoiceNumber, CancellationToken ct)
    {
        var (_, c) = await router.ResolveAsync(companyCode, "ReturnedInvoices", ct);
        return await providers.Resolve<IErpSalesProvider>(c.Provider).GetReturnedInvoicesAsync(c, skip, take, invoiceNumber, ct);
    }

    /// <summary>Read receipts from the configured company route.</summary>
    public async Task<ErpPage<ErpReceiptLine>> GetReceiptsAsync(string companyCode, int skip, int take, int? receiptId, CancellationToken ct)
    {
        var (_, c) = await router.ResolveAsync(companyCode, "Receipts", ct);
        return await providers.Resolve<IErpSalesProvider>(c.Provider).GetReceiptsAsync(c, skip, take, receiptId, ct);
    }

    /// <summary>Read settlements from the configured company route.</summary>
    public async Task<ErpPage<ErpSettlement>> GetSettlementsAsync(string companyCode, int skip, int take, int? invoiceId, CancellationToken ct)
    {
        var (_, c) = await router.ResolveAsync(companyCode, "Settlements", ct);
        return await providers.Resolve<IErpSalesProvider>(c.Provider).GetSettlementsAsync(c, skip, take, invoiceId, ct);
    }

    /// <summary>Read distributions from the configured company route.</summary>
    public async Task<ErpPage<ErpDistributionLine>> GetDistributionsAsync(string companyCode, int skip, int take, int? invoiceId, CancellationToken ct)
    {
        var (_, c) = await router.ResolveAsync(companyCode, "Distributions", ct);
        return await providers.Resolve<IErpSalesProvider>(c.Provider).GetDistributionsAsync(c, skip, take, invoiceId, ct);
    }

    /// <summary>Read order items for a verified external ERP customer ID.</summary>
    public async Task<ErpPage<ErpOrderItem>> GetCustomerOrdersAsync(string companyCode, int customerId, int skip, int take, CancellationToken ct)
    {
        var (_, c) = await router.ResolveAsync(companyCode, "Orders", ct);
        return await providers.Resolve<IErpSalesProvider>(c.Provider).GetCustomerOrdersAsync(c, customerId, skip, take, ct);
    }
}
