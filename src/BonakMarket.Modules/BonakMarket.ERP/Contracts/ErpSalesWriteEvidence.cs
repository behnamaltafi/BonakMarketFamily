#nullable enable

namespace BonakMarket.ERP.Contracts;

/// <summary>Source-bound command evidence, without raw requests, credentials or response text.</summary>
public sealed record ErpSalesWriteEvidence(
    string CompanyCode,
    string SourceCode,
    string Operation,
    Guid CorrelationId,
    string RequestFingerprint,
    int? LocalOrderId,
    int? StoreId,
    int? ExternalCustomerId,
    IReadOnlyList<ErpOrderQuantity> ExpectedQuantities,
    IReadOnlyList<ErpSalesWriteDocument> Documents,
    IReadOnlyList<ErpObservedInvoice> Invoices,
    DateTime? VerifiedUtc)
{
    /// <summary>Present only for explicitly queued native request-only orders.</summary>
    public ErpQueuedOrderDispatch? Dispatch { get; init; }
    /// <summary>Present only when enrollment originated from a verified applied-payment message.</summary>
    public ErpAppliedPaymentEvidence? Payment { get; init; }
    /// <summary>Exact invoice and receipt request bound before the automatic treasury submission.</summary>
    public ErpReceiptDispatchEvidence? Receipt { get; init; }
}
