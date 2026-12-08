using System.Globalization;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Services;

namespace BonakMarket.ERP.Providers.Varanegar;

/// <summary>Maps the documented Varanegar sales, treasury and distribution feeds.</summary>
public sealed class VaranegarSalesProvider(VaranegarODataClient odata) : IErpSalesProvider
{
    public string SystemName => "Varanegar";

    public Task<ErpPage<ErpOrderItem>> GetOrdersAsync(ErpConnection c, int skip, int take, int? orderId, CancellationToken ct)
        => ReadAsync<ErpOrderItem>(c, Settings(c).OrdersPath, "OrderItemId", "OrderId", orderId, skip, take,
            x => x.ItemId > 0 && x.OrderId > 0, x => x.OrderId, ct);

    public Task<ErpPage<ErpInvoice>> GetInvoicesAsync(ErpConnection c, int skip, int take, int? orderId, CancellationToken ct)
        => ReadAsync<ErpInvoice>(c, Settings(c).InvoicesPath, "Id", "OrderRef", orderId, skip, take,
            x => x.Id > 0, x => x.OrderId, ct);

    public Task<ErpPage<ErpInvoiceLine>> GetInvoiceDetailsAsync(ErpConnection c, int skip, int take, int? invoiceId, CancellationToken ct)
        => ReadAsync<ErpInvoiceLine>(c, Settings(c).InvoiceDetailsPath, "Id", "SaleId", invoiceId, skip, take,
            x => x.Id > 0, x => x.InvoiceId, ct);

    public Task<ErpPage<ErpReturnLine>> GetReturnedInvoicesAsync(ErpConnection c, int skip, int take, int? invoiceNumber, CancellationToken ct)
        => ReadAsync<ErpReturnLine>(c, Settings(c).ReturnedInvoicesPath, "Id", "SaleNo", invoiceNumber, skip, take,
            x => x.Id > 0, x => x.InvoiceNumber, ct);

    public Task<ErpPage<ErpReceiptLine>> GetReceiptsAsync(ErpConnection c, int skip, int take, int? receiptId, CancellationToken ct)
        => ReadAsync<ErpReceiptLine>(c, Settings(c).ReceiptsPath, "ReceiptId,ReceiptNo", "ReceiptId", receiptId, skip, take,
            x => x.ReceiptId > 0, x => x.ReceiptId, ct);

    public Task<ErpPage<ErpSettlement>> GetSettlementsAsync(ErpConnection c, int skip, int take, int? invoiceId, CancellationToken ct)
        => ReadAsync<ErpSettlement>(c, Settings(c).SettlementsPath, "Id", "SaleId", invoiceId, skip, take,
            x => x.Id > 0, x => x.InvoiceId, ct);

    public Task<ErpPage<ErpDistributionLine>> GetDistributionsAsync(ErpConnection c, int skip, int take, int? invoiceId, CancellationToken ct)
        => ReadAsync<ErpDistributionLine>(c, Settings(c).DistributionsPath, "DistNo,SaleRef,SaleVocherNo", "SaleRef", invoiceId, skip, take,
            x => x.DistributionNumber > 0, x => x.InvoiceId, ct);

    public Task<ErpPage<ErpOrderItem>> GetCustomerOrdersAsync(ErpConnection c, int customerId, int skip, int take, CancellationToken ct)
        => ReadAsync<ErpOrderItem>(c, Settings(c).OrdersPath, "OrderItemId", "CustRef", customerId, skip, take,
            x => x.ItemId > 0 && x.OrderId > 0, x => x.CustomerId, ct);

    private static VaranegarSettings Settings(ErpConnection c) => ErpSettingsJson.Read<VaranegarSettings>(c.ProviderSettingsJson);

    private async Task<ErpPage<T>> ReadAsync<T>(ErpConnection c, string path, string orderBy, string field, int? id,
        int skip, int take, Func<T, bool> valid, Func<T, int?> match, CancellationToken ct)
    {
        if (id is <= 0)
            throw new ErpIntegrationException("invalid_external_id");

        var filter = id.HasValue ? field + " eq " + id.Value.ToString(CultureInfo.InvariantCulture) : null;
        var rows = await odata.ReadAsync<T>(c, path, skip, take, orderBy, filter, ct, requireSamePath: true);
        if (rows.Any(x => !valid(x)))
            throw new ErpIntegrationException("invalid_external_id");
        if (id.HasValue && rows.Any(x => match(x) != id))
            throw new ErpIntegrationException("sales_filter_mismatch");

        return new ErpPage<T>(rows);
    }
}
