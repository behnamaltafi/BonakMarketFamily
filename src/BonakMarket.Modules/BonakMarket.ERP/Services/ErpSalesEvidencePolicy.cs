using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Services;

/// <summary>Validates immutable sales evidence and independently observed document identities.</summary>
public static class ErpSalesEvidencePolicy
{
    internal static ErpSalesWriteEvidence Create(ErpConnection connection, string operation, Guid correlationId,
        object request, ErpOrderRequest order, int? nativeOrderId, int? storeId)
    {
        if (correlationId == Guid.Empty || request == null || string.IsNullOrWhiteSpace(connection.SourceCode))
            throw new ErpIntegrationException("invalid_sales_evidence");
        return new ErpSalesWriteEvidence(connection.CompanyCode, connection.SourceCode, operation, correlationId,
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request))),
            nativeOrderId, storeId, order?.CustomerId,
            order == null ? Array.Empty<ErpOrderQuantity>() : Aggregate(order.Lines.Select(x => new ErpOrderQuantity(x.ProductId, x.Quantity))),
            Array.Empty<ErpSalesWriteDocument>(), Array.Empty<ErpObservedInvoice>(), null);
    }

    /// <summary>Aggregate a bounded collection of positive external quantities without rounding.</summary>
    public static IReadOnlyList<ErpOrderQuantity> Aggregate(IEnumerable<ErpOrderQuantity> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var rows = lines.Take(10001).ToArray();
        if (rows.Length is < 1 or > 10000 || rows.Any(x => x == null || x.ProductId <= 0 || x.Quantity <= 0))
            throw new ErpIntegrationException("invalid_order_quantities");
        try
        {
            return rows.GroupBy(x => x.ProductId).OrderBy(x => x.Key)
                .Select(x => new ErpOrderQuantity(x.Key, x.Sum(v => v.Quantity))).ToArray();
        }
        catch (OverflowException)
        {
            throw new ErpIntegrationException("invalid_order_quantities");
        }
    }

    /// <summary>Verify order items against the exact document IDs/numbers and the original submitted quantities.</summary>
    public static void VerifyOrders(ErpSalesWriteEvidence evidence, IReadOnlyList<ErpOrderItem> rows)
    {
        if (evidence.Operation != "CreateOrder" || evidence.ExternalCustomerId is not > 0 ||
            evidence.ExpectedQuantities.Count == 0 || evidence.Documents.Count is < 1 or > 100)
            throw new ErpIntegrationException("order_readback_evidence_required");

        var documents = OrderDocuments(evidence.Documents);
        if (rows.Count == 0 || rows.Any(x => x.ItemId <= 0 || x.CustomerId != evidence.ExternalCustomerId ||
            x.Quantity is not > 0 || !documents.TryGetValue(x.OrderId, out var number) || x.OrderNumber != number) ||
            rows.Select(x => x.ItemId).Distinct().Count() != rows.Count ||
            !documents.Keys.ToHashSet().SetEquals(rows.Select(x => x.OrderId)))
            throw new ErpIntegrationException("order_readback_mismatch");

        var actual = Aggregate(rows.Select(x => new ErpOrderQuantity(x.ProductId, x.Quantity.Value)));
        if (!actual.SequenceEqual(evidence.ExpectedQuantities))
            throw new ErpIntegrationException("order_readback_quantity_mismatch");
    }

    internal static Dictionary<int, int> OrderDocuments(IReadOnlyList<ErpSalesWriteDocument> documents)
    {
        // Varanegar documents the Persian request type. The English name is also accepted
        // as a candidate wire value; unrecognized types are never interpreted as an order.
        var orders = new Dictionary<int, int>();
        foreach (var document in documents)
        {
            if (document.DocumentType is not ("Order" or "\u062f\u0631\u062e\u0648\u0627\u0633\u062a"))
                throw new ErpIntegrationException("order_document_type_unverified");
            if (document.Id <= 0 || !int.TryParse(document.Number, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ||
                number <= 0 || !orders.TryAdd(document.Id, number))
                throw new ErpIntegrationException("invalid_order_document_identity");
        }
        return orders;
    }
}
