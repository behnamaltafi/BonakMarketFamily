#nullable enable
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

/// <summary>Read-only sales and treasury capabilities; no local order or payment mutation.</summary>
public interface IErpSalesProvider : IErpProvider
{
    /// <summary>Read a bounded page, optionally scoped to the documented external identifier.</summary>
    Task<ErpPage<ErpOrderItem>> GetOrdersAsync(ErpConnection connection, int skip, int take, int? orderId, CancellationToken ct);

    /// <summary>Read a bounded page, optionally scoped to the documented external identifier.</summary>
    Task<ErpPage<ErpInvoice>> GetInvoicesAsync(ErpConnection connection, int skip, int take, int? orderId, CancellationToken ct);

    /// <summary>Read a bounded page, optionally scoped to the documented external identifier.</summary>
    Task<ErpPage<ErpInvoiceLine>> GetInvoiceDetailsAsync(ErpConnection connection, int skip, int take, int? invoiceId, CancellationToken ct);

    /// <summary>Read a bounded page, optionally scoped to the documented external identifier.</summary>
    Task<ErpPage<ErpReturnLine>> GetReturnedInvoicesAsync(ErpConnection connection, int skip, int take, int? invoiceNumber, CancellationToken ct);

    /// <summary>Read a bounded page, optionally scoped to the documented external identifier.</summary>
    Task<ErpPage<ErpReceiptLine>> GetReceiptsAsync(ErpConnection connection, int skip, int take, int? receiptId, CancellationToken ct);

    /// <summary>Read a bounded page, optionally scoped to the documented external identifier.</summary>
    Task<ErpPage<ErpSettlement>> GetSettlementsAsync(ErpConnection connection, int skip, int take, int? invoiceId, CancellationToken ct);

    /// <summary>Read a bounded page, optionally scoped to the documented external identifier.</summary>
    Task<ErpPage<ErpDistributionLine>> GetDistributionsAsync(ErpConnection connection, int skip, int take, int? invoiceId, CancellationToken ct);
    /// <summary>Read a bounded page of order items belonging to a specific ERP customer.</summary>
    Task<ErpPage<ErpOrderItem>> GetCustomerOrdersAsync(ErpConnection connection, int customerId, int skip, int take, CancellationToken ct);
}
