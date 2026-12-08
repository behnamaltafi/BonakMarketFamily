#nullable enable
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

/// <summary>Prepares validated, single-submission operations for the durable write journal.</summary>
public interface IErpSalesWriteProvider : IErpProvider
{
    /// <summary>Prepare an order request or request plus invoice.</summary>
    Func<CancellationToken, Task<ErpSalesWriteResult>> PrepareOrder(ErpConnection connection, ErpOrderRequest request, bool withInvoice);
    /// <summary>Prepare cancellation by exactly one order identifier.</summary>
    Func<CancellationToken, Task<ErpSalesWriteResult>> PrepareCancel(ErpConnection connection, int? orderId, Guid? orderReferenceKey);
    /// <summary>Prepare a deposit receipt and its settlement.</summary>
    Func<CancellationToken, Task<ErpSalesWriteResult>> PrepareReceipt(ErpConnection connection, ErpReceiptRequest request);
    /// <summary>Prepare explicit settlement of a pre-existing receipt.</summary>
    Func<CancellationToken, Task<ErpSalesWriteResult>> PrepareSettlement(ErpConnection connection, ErpSettlementRequest request);
    /// <summary>Prepare registration of a distribution record.</summary>
    Func<CancellationToken, Task<ErpSalesWriteResult>> PrepareDistribution(ErpConnection connection, ErpDistributionRequest request);
    /// <summary>Prepare an approved warehouse exit voucher.</summary>
    Func<CancellationToken, Task<ErpSalesWriteResult>> PrepareStockExit(ErpConnection connection, int distributionNumber, int distributionCenterCode);
    /// <summary>Read the ERP-calculated preview without writing a local or ERP order.</summary>
    Task<IReadOnlyList<ErpOrderPreviewLine>> PreviewOrderAsync(ErpConnection connection, ErpOrderRequest request, CancellationToken ct);
    /// <summary>Read the distribution exit report, not a write.</summary>
    Task<IReadOnlyList<ErpDistributionExitLine>> GetDistributionExitFormAsync(ErpConnection connection, ErpDistributionExitQuery request, CancellationToken ct);
}
