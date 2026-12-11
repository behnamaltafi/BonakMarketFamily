using System;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Services;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.ERP;

[TestFixture]
public sealed class ErpReceiptAutomationPolicyTests
{
    private static ErpSalesWriteEvidence Evidence() => new("company", "source", "CreateReceipt", Guid.NewGuid(), new string('A', 64),
        42, 1, 23, new[] { new ErpOrderQuantity(50, 12m) },
        new[] { new ErpSalesWriteDocument(301, "401", "Receipt") }, Array.Empty<ErpObservedInvoice>(), null)
    {
        Receipt = new ErpReceiptDispatchEvidence(201, 202, 1, 12000m, "IRT", "BM-P-42")
    };

    private static ErpInvoice Invoice(decimal settled = 0) => new(201, 202, null, 23, 101, 12000m, settled);
    private static ErpInvoiceLine Line() => new(1, 201, 202, 50, 12m, null, null)
    {
        CustomerId = 23, IsDeleted = false, IsPrize = 0
    };

    [Test]
    public void Amount_conversion_requires_exact_explicit_units()
    {
        Assert.That(ErpReceiptAutomationPolicy.ConvertAmount(120000, "IRR"), Is.EqualTo(120000m));
        Assert.That(ErpReceiptAutomationPolicy.ConvertAmount(120000, "IRT"), Is.EqualTo(12000m));
        Assert.Throws<ErpIntegrationException>(() => ErpReceiptAutomationPolicy.ConvertAmount(120001, "IRT"));
        Assert.Throws<ErpIntegrationException>(() => ErpReceiptAutomationPolicy.ConvertAmount(120000, null));
    }

    [TestCase(1L, "IRR", 1L)]
    [TestCase(10L, "IRT", 1L)]
    [TestCase(999999999999L, "IRR", 999999999999L)]
    [TestCase(9999999999990L, "IRT", 999999999999L)]
    public void Receipt_conversion_accepts_exact_supported_boundary(long rials, string code, long expected)
        => Assert.That(ErpReceiptAutomationPolicy.ConvertAmount(rials, code), Is.EqualTo((decimal)expected));

    [TestCase(0L, "IRR")]
    [TestCase(-1L, "IRR")]
    [TestCase(1L, "IRT")]
    [TestCase(1000000000000L, "IRR")]
    [TestCase(10000000000000L, "IRT")]
    [TestCase(10L, "irt")]
    [TestCase(10L, "USD")]
    public void Receipt_conversion_rejects_unrepresentable_amount_without_rounding(long rials, string code)
        => Assert.That(Assert.Throws<ErpIntegrationException>(() =>
            ErpReceiptAutomationPolicy.ConvertAmount(rials, code)).Code, Is.EqualTo("erp_receipt_amount_conversion_invalid"));

    [Test]
    public void Full_unpaid_invoice_with_exact_quantities_is_eligible()
        => Assert.DoesNotThrow(() => ErpReceiptAutomationPolicy.ValidateInvoice(Evidence(), Invoice(), 101,
            new[] { Line() }, Array.Empty<ErpSettlement>(), 12000m));

    [Test]
    public void Previously_settled_or_partial_or_wrong_quantity_invoice_is_blocked()
    {
        Assert.Throws<ErpIntegrationException>(() => ErpReceiptAutomationPolicy.ValidateInvoice(Evidence(), Invoice(100), 101,
            new[] { Line() }, Array.Empty<ErpSettlement>(), 12000m));
        Assert.Throws<ErpIntegrationException>(() => ErpReceiptAutomationPolicy.ValidateInvoice(Evidence(), Invoice(), 101,
            new[] { Line() }, Array.Empty<ErpSettlement>(), 11000m));
        Assert.Throws<ErpIntegrationException>(() => ErpReceiptAutomationPolicy.ValidateInvoice(Evidence(), Invoice(), 101,
            new[] { Line() with { Quantity = 11m } }, Array.Empty<ErpSettlement>(), 12000m));
        Assert.Throws<ErpIntegrationException>(() => ErpReceiptAutomationPolicy.ValidateInvoice(Evidence(), Invoice(), 101,
            new[] { Line() with { IsDeleted = null } }, Array.Empty<ErpSettlement>(), 12000m));
        Assert.Throws<ErpIntegrationException>(() => ErpReceiptAutomationPolicy.ValidateInvoice(Evidence(), Invoice(), 101,
            new[] { Line() }, new[] { new ErpSettlement(1, 201, 301, 100m, null) }, 12000m));
    }

    [Test]
    public void Reported_receipt_plan_must_match_invoice_and_current_policy()
    {
        var evidence = Evidence();
        var policy = new ErpPaymentAutomationSettings { BankAccountId = 1, ReceiptCurrencyCode = "IRT" };
        Assert.DoesNotThrow(() => ErpReceiptAutomationPolicy.ValidateReportedPlan(evidence, Invoice(), 12000m, policy));

        Assert.That(Assert.Throws<ErpIntegrationException>(() => ErpReceiptAutomationPolicy.ValidateReportedPlan(
            evidence with { Receipt = null }, Invoice(), 12000m, policy)).Code, Is.EqualTo("erp_receipt_evidence_mismatch"));
        Assert.Throws<ErpIntegrationException>(() => ErpReceiptAutomationPolicy.ValidateReportedPlan(
            evidence, Invoice() with { Number = 203 }, 12000m, policy));
        Assert.Throws<ErpIntegrationException>(() => ErpReceiptAutomationPolicy.ValidateReportedPlan(
            evidence, Invoice(), 12001m, policy));
        policy.BankAccountId = 2;
        Assert.Throws<ErpIntegrationException>(() => ErpReceiptAutomationPolicy.ValidateReportedPlan(
            evidence, Invoice(), 12000m, policy));
        policy.BankAccountId = 1;
        policy.ReceiptCurrencyCode = "IRR";
        Assert.Throws<ErpIntegrationException>(() => ErpReceiptAutomationPolicy.ValidateReportedPlan(
            evidence, Invoice(), 12000m, policy));
    }

    [Test]
    public void Readback_requires_exact_returned_receipt_and_settlement()
    {
        var receipts = new[] { new ErpReceiptLine(301, 401, null, 23, 0m, 0m, 12000m) };
        var settlements = new[] { new ErpSettlement(1, 201, 301, 12000m, null) };
        Assert.DoesNotThrow(() => ErpReceiptAutomationPolicy.VerifyReceipt(Evidence(), receipts, settlements, Invoice(12000)));
        Assert.Throws<ErpIntegrationException>(() => ErpReceiptAutomationPolicy.VerifyReceipt(Evidence(),
            new[] { receipts[0] with { CashAmount = null } }, settlements, Invoice(12000)));
        Assert.Throws<ErpIntegrationException>(() => ErpReceiptAutomationPolicy.VerifyReceipt(Evidence(),
            new[] { receipts[0] with { ChequeAmount = null } }, settlements, Invoice(12000)));
        Assert.Throws<ErpIntegrationException>(() => ErpReceiptAutomationPolicy.VerifyReceipt(Evidence(), receipts,
            new[] { settlements[0] with { ReceiptId = 302 } }, Invoice(12000)));
        Assert.Throws<ErpIntegrationException>(() => ErpReceiptAutomationPolicy.VerifyReceipt(Evidence(), receipts,
            settlements, Invoice(11000)));
    }
}
