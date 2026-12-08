using System;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Services;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.ERP;

[TestFixture]
public class ErpSalesEvidencePolicyTests
{
    private static ErpSalesWriteEvidence Evidence() => new("company", "source", "CreateOrder", Guid.NewGuid(), new string('A', 64),
        10, 1, 23, new[] { new ErpOrderQuantity(50, 12m), new ErpOrderQuantity(60, 2m) },
        new[] { new ErpSalesWriteDocument(101, "201", "Order"), new ErpSalesWriteDocument(102, "202", "Order") },
        Array.Empty<ErpObservedInvoice>(), null);

    private static ErpOrderItem[] Items() => new[]
    {
        new ErpOrderItem(1, 101, 201, null, 23, 50, 5m, null, null, null),
        new ErpOrderItem(2, 102, 202, null, 23, 50, 7m, null, null, null),
        new ErpOrderItem(3, 102, 202, null, 23, 60, 2m, null, null, null)
    };

    [Test]
    public void Split_orders_reconcile_exact_quantities_and_identifiers()
        => Assert.DoesNotThrow(() => ErpSalesEvidencePolicy.VerifyOrders(Evidence(), Items()));

    [Test]
    public void Wrong_customer_or_missing_document_never_reconciles()
    {
        var items = Items();
        items[0] = items[0] with { CustomerId = 24 };
        Assert.That(Assert.Throws<ErpIntegrationException>(() => ErpSalesEvidencePolicy.VerifyOrders(Evidence(), items)).Code,
            Is.EqualTo("order_readback_mismatch"));
        Assert.That(Assert.Throws<ErpIntegrationException>(() => ErpSalesEvidencePolicy.VerifyOrders(Evidence(), new[] { items[1], items[2] })).Code,
            Is.EqualTo("order_readback_mismatch"));
    }

    [Test]
    public void Quantity_mismatch_does_not_authorize_reconciliation()
    {
        var items = Items();
        items[0] = items[0] with { Quantity = 6m };
        Assert.That(Assert.Throws<ErpIntegrationException>(() => ErpSalesEvidencePolicy.VerifyOrders(Evidence(), items)).Code,
            Is.EqualTo("order_readback_quantity_mismatch"));
    }

    [Test]
    public void Duplicate_row_or_unverified_document_type_is_rejected()
    {
        var items = Items();
        items[2] = items[2] with { ItemId = 1 };
        Assert.That(Assert.Throws<ErpIntegrationException>(() => ErpSalesEvidencePolicy.VerifyOrders(Evidence(), items)).Code,
            Is.EqualTo("order_readback_mismatch"));
        var evidence = Evidence() with { Documents = new[] { new ErpSalesWriteDocument(101, "201", "Invoice") } };
        Assert.That(Assert.Throws<ErpIntegrationException>(() => ErpSalesEvidencePolicy.VerifyOrders(evidence, Items())).Code,
            Is.EqualTo("order_document_type_unverified"));
    }
    [Test]
    public void Preview_fingerprint_binds_exact_route_source_and_request()
    {
        var evidence = Evidence() with
        {
            Dispatch = new ErpQueuedOrderDispatch(new DateOnly(2024, 3, 20), 1, Guid.NewGuid(), Guid.NewGuid())
        };
        var original = ErpNativeOrderQueue.PreviewFingerprint(evidence);
        Assert.That(original, Is.EqualTo(ErpNativeOrderQueue.PreviewFingerprint(evidence)));
        Assert.That(ErpNativeOrderQueue.PreviewFingerprint(evidence with { SourceCode = "changed" }), Is.Not.EqualTo(original));
        Assert.That(ErpNativeOrderQueue.PreviewFingerprint(evidence with { RequestFingerprint = new string('B', 64) }), Is.Not.EqualTo(original));
        Assert.That(ErpNativeOrderQueue.PreviewFingerprint(evidence with
        {
            Dispatch = evidence.Dispatch with { RouteRevision = Guid.NewGuid() }
        }), Is.Not.EqualTo(original));
    }

}
