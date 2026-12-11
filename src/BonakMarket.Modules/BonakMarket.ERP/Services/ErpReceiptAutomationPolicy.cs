using BonakMarket.ERP.Contracts;

namespace BonakMarket.ERP.Services;

/// <summary>Conservative full-payment settlement policy for one verified invoice only.</summary>
public static class ErpReceiptAutomationPolicy
{
    private const int RialsPerToman = 10;
    private const long MaximumReceiptAmount = 999999999999L;

    /// <summary>Convert verified whole rials to the explicitly configured exact ERP unit.</summary>
    public static decimal ConvertAmount(long amountRial, string currencyCode)
    {
        if (amountRial <= 0 || currencyCode is not ("IRR" or "IRT") ||
            (currencyCode == "IRT" && amountRial % RialsPerToman != 0))
            throw new ErpIntegrationException("erp_receipt_amount_conversion_invalid");
        var amount = currencyCode == "IRR" ? amountRial : amountRial / RialsPerToman;
        if (amount > MaximumReceiptAmount)
            throw new ErpIntegrationException("erp_receipt_amount_conversion_invalid");
        return amount;
    }

    /// <summary>Verify full invoice amount and exact invoice item quantities before settlement.</summary>
    public static void ValidateInvoice(ErpSalesWriteEvidence evidence, ErpInvoice invoice, int orderId,
        IReadOnlyList<ErpInvoiceLine> lines, IReadOnlyList<ErpSettlement> settlements, decimal expectedAmount)
    {
        if (invoice == null || invoice.Id <= 0 || invoice.Number <= 0 || invoice.OrderId != orderId ||
            invoice.CustomerId != evidence.ExternalCustomerId || invoice.PayableAmount != expectedAmount ||
            invoice.SettledAmount != 0m || settlements.Count != 0)
            throw new ErpIntegrationException("erp_invoice_amount_or_settlement_mismatch");

        if (lines.Count == 0 || lines.Any(x => x.Id <= 0 || x.InvoiceId != invoice.Id ||
            x.InvoiceNumber != invoice.Number || x.CustomerId != evidence.ExternalCustomerId ||
            x.IsDeleted != false || x.IsPrize != 0 || x.Quantity is not > 0) ||
            lines.Select(x => x.Id).Distinct().Count() != lines.Count ||
            !ErpSalesEvidencePolicy.Aggregate(lines.Select(x => new ErpOrderQuantity(x.ProductId, x.Quantity.Value)))
                .SequenceEqual(evidence.ExpectedQuantities))
            throw new ErpIntegrationException("erp_invoice_item_mismatch");
    }

    internal static void ValidateReportedPlan(ErpSalesWriteEvidence evidence, ErpInvoice invoice, decimal amount,
        ErpPaymentAutomationSettings policy)
    {
        if (evidence.Receipt == null || evidence.Receipt.InvoiceId != invoice.Id ||
            evidence.Receipt.InvoiceNumber != invoice.Number || evidence.Receipt.Amount != amount ||
            evidence.Receipt.BankAccountId != policy.BankAccountId || evidence.Receipt.CurrencyCode != policy.ReceiptCurrencyCode)
            throw new ErpIntegrationException("erp_receipt_evidence_mismatch");
    }

    /// <summary>Recognize only a single explicitly typed receipt identity.</summary>
    public static ErpSalesWriteDocument ReceiptDocument(IReadOnlyList<ErpSalesWriteDocument> documents)
    {
        if (documents.Count != 1 || documents[0].Id <= 0 ||
            documents[0].DocumentType is not ("Receipt" or "\u062f\u0631\u06cc\u0627\u0641\u062a") ||
            !int.TryParse(documents[0].Number, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var number) || number <= 0)
            throw new ErpIntegrationException("erp_receipt_document_identity_unverified");
        return documents[0];
    }

    /// <summary>Verify deposit and settlement by exact returned receipt ID, invoice ID and amount.</summary>
    public static void VerifyReceipt(ErpSalesWriteEvidence evidence, IReadOnlyList<ErpReceiptLine> receipts,
        IReadOnlyList<ErpSettlement> settlements, ErpInvoice invoice)
    {
        var plan = evidence.Receipt ?? throw new ErpIntegrationException("erp_receipt_evidence_missing");
        var document = ReceiptDocument(evidence.Documents);
        var number = int.Parse(document.Number, System.Globalization.CultureInfo.InvariantCulture);
        if (receipts.Count != 1 || receipts[0].ReceiptId != document.Id || receipts[0].Number != number ||
            receipts[0].CustomerId != evidence.ExternalCustomerId || receipts[0].DepositAmount != plan.Amount ||
            receipts[0].CashAmount != 0m || receipts[0].ChequeAmount != 0m ||
            settlements.Count == 0 || settlements.Any(x => x.Id <= 0 || x.InvoiceId != plan.InvoiceId ||
                x.ReceiptId != document.Id || x.Amount is not > 0) ||
            settlements.Select(x => x.Id).Distinct().Count() != settlements.Count ||
            settlements.Sum(x => x.Amount.Value) != plan.Amount ||
            invoice.Id != plan.InvoiceId || invoice.Number != plan.InvoiceNumber ||
            invoice.CustomerId != evidence.ExternalCustomerId || invoice.PayableAmount != plan.Amount ||
            invoice.SettledAmount != plan.Amount)
            throw new ErpIntegrationException("erp_receipt_readback_mismatch");
    }
}
