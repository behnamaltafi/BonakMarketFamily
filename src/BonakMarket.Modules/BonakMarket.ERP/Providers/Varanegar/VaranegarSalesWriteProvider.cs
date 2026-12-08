using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;
using BonakMarket.ERP.Services;
using static BonakMarket.ERP.Providers.Varanegar.VaranegarSalesWriteValidation;

namespace BonakMarket.ERP.Providers.Varanegar;

/// <summary>Explicit Varanegar sales and treasury commands. Prepared commands are invoked once by the application journal.</summary>
public sealed class VaranegarSalesWriteProvider(ErpHttpClient http, ErpEndpointPolicy endpoints) : IErpSalesWriteProvider
{
    private static readonly JsonSerializerOptions WriteJson = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private static readonly JsonSerializerOptions ReadJson = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    public string SystemName => "Varanegar";

    public Func<CancellationToken, Task<ErpSalesWriteResult>> PrepareOrder(ErpConnection c, ErpOrderRequest request, bool withInvoice)
    {
        var settings = Settings(c);
        Require(settings.EnableOrderWrites, "sales_writes_disabled");
        var body = OrderBody(request, settings, withInvoice, false);
        return Prepare(c, settings.OrderWritePath, body, true, "ActionType=" + (withInvoice ? "5" : "1"));
    }

    public Func<CancellationToken, Task<ErpSalesWriteResult>> PrepareCancel(ErpConnection c, int? orderId, Guid? orderReferenceKey)
    {
        var settings = Settings(c);
        Require(settings.EnableOrderWrites, "sales_writes_disabled");
        Require((orderId is > 0 && orderReferenceKey == null) ||
            (orderId == null && orderReferenceKey.HasValue && orderReferenceKey != Guid.Empty), "invalid_order_cancel_reference");

        // Explicit nulls are required for the unused identifier in the documented contract.
        var body = JsonSerializer.Serialize(new { OrderRef = orderId, ReferenceKey = orderReferenceKey });
        return Prepare(c, settings.OrderCancelPath, body, false);
    }

    public Func<CancellationToken, Task<ErpSalesWriteResult>> PrepareReceipt(ErpConnection c, ErpReceiptRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var settings = Settings(c);
        Require(settings.EnableReceiptWrites, "sales_writes_disabled");
        Currency(settings.SalesCurrencyCode, request.AmountCurrencyCode);
        Text(request.ReferenceNo, 20);
        Positive(request.InvoiceId);
        Positive(request.BankAccountId);
        Require(request.Amount > 0 && request.OrderReferenceKey != Guid.Empty, "invalid_receipt_amount_or_reference");
        Money(request.Amount, true);
        var body = JsonSerializer.Serialize(new[]
        {
            new
            {
                ReferenceKey = request.OrderReferenceKey,
                request.ReferenceNo,
                ReceiptDate = PersianDate(request.ReceiptDate),
                SaleId = request.InvoiceId,
                request.BankAccountId,
                ReceiptAmount = request.Amount
            }
        }, WriteJson);
        return Prepare(c, settings.ReceiptWritePath, body, true);
    }

    public Func<CancellationToken, Task<ErpSalesWriteResult>> PrepareSettlement(ErpConnection c, ErpSettlementRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var settings = Settings(c);
        Require(settings.EnableReceiptWrites, "sales_writes_disabled");
        Currency(settings.SalesCurrencyCode, request.AmountCurrencyCode);
        Positive(request.ReceiptNumber);
        Positive(request.InvoiceNumber);
        Positive(request.DistributionCenterCode);
        Require(request.SettlementTypeCode is 1 or 2 or 11, "invalid_settlement_type");
        Require(request.SettlementTypeCode == 1 ? request.ReferenceId == 0 : request.ReferenceId > 0, "invalid_settlement_reference");
        Require(request.Amount > 0, "invalid_settlement_amount");
        Money(request.Amount, true);
        Text(request.SalesOfficeName, 200);
        var body = JsonSerializer.Serialize(new
        {
            ReceiptNo = request.ReceiptNumber,
            SaleNo = request.InvoiceNumber,
            request.SettlementTypeCode,
            DCCode = request.DistributionCenterCode,
            RefrenceId = request.ReferenceId,
            settlementAmount = request.Amount,
            settlementDate = PersianDate(request.Date),
            DCSaleOfficeName = request.SalesOfficeName
        });
        return Prepare(c, settings.SettlementWritePath, body, false);
    }

    public Func<CancellationToken, Task<ErpSalesWriteResult>> PrepareDistribution(ErpConnection c, ErpDistributionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var settings = Settings(c);
        Require(settings.EnableDistributionWrites, "sales_writes_disabled");
        Positive(request.DistributionCenterCode);
        Positive(request.DistributionPath);
        Text(request.DistributorCode, 100);
        Text(request.TruckCode, 100);
        Text(request.DriverCode, 100);
        Text(request.SalesOfficeName, 200);
        Require((request.VoucherNumber is > 0 && request.InvoiceNumber == null) ||
            (request.InvoiceNumber is > 0 && request.VoucherNumber == null), "invalid_distribution_document");
        var body = JsonSerializer.Serialize(new
        {
            DistDate = request.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DistributerCode = request.DistributorCode,
            request.TruckCode,
            request.DriverCode,
            DCCode = request.DistributionCenterCode,
            DCSaleOfficeName = request.SalesOfficeName,
            SaleVoucherNo = request.VoucherNumber,
            SaleNo = request.InvoiceNumber,
            DistPath = request.DistributionPath
        });
        return Prepare(c, settings.DistributionWritePath, body, false);
    }

    public Func<CancellationToken, Task<ErpSalesWriteResult>> PrepareStockExit(ErpConnection c, int distributionNumber, int distributionCenterCode)
    {
        var settings = Settings(c);
        Require(settings.EnableDistributionWrites, "sales_writes_disabled");
        Positive(distributionNumber);
        Positive(distributionCenterCode);
        return Prepare(c, settings.StockExitPath, JsonSerializer.Serialize(new
        {
            DistNo = distributionNumber,
            DCCode = distributionCenterCode,
            ExitStatus = 1
        }), false);
    }

    public async Task<IReadOnlyList<ErpOrderPreviewLine>> PreviewOrderAsync(ErpConnection c, ErpOrderRequest request, CancellationToken ct)
    {
        var settings = Settings(c);
        Require(settings.EnableSalesReportPosts, "sales_report_posts_disabled");
        var body = OrderBody(request, settings, false, true);
        using var doc = await http.PostOnceAsync(c, Endpoint(c, settings.OrderPreviewPath), body, ct, "erp_report_outcome_unknown");
        var rows = ReadRows<ErpOrderPreviewLine>(doc.RootElement);
        Require(rows.Count > 0 && rows.All(x => x.ProductId > 0 && x.Quantity > 0), "invalid_sales_preview_response");
        return rows;
    }

    public async Task<IReadOnlyList<ErpDistributionExitLine>> GetDistributionExitFormAsync(ErpConnection c, ErpDistributionExitQuery request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var settings = Settings(c);
        Require(settings.EnableSalesReportPosts, "sales_report_posts_disabled");
        Positive(request.DistributionCenterCode);
        Positive(request.FiscalYear);
        Positive(request.FromDistributionNumber);
        Require(request.ToDistributionNumber >= request.FromDistributionNumber &&
            (long)request.ToDistributionNumber - request.FromDistributionNumber <= 100, "invalid_distribution_range");
        Text(request.Status, 80);
        var body = JsonSerializer.Serialize(new
        {
            DCCode = request.DistributionCenterCode,
            AccYear = request.FiscalYear,
            DistNo1 = request.FromDistributionNumber,
            DistNo2 = request.ToDistributionNumber,
            DistStatus = request.Status
        });
        using var doc = await http.PostOnceAsync(c, Endpoint(c, settings.DistributionExitReportPath), body, ct, "erp_report_outcome_unknown");
        var rows = ReadRows<ErpDistributionExitLine>(doc.RootElement);
        Require(rows.All(x => x.ProductId > 0), "invalid_sales_preview_response");
        return rows;
    }

    private static VaranegarSettings Settings(ErpConnection c)
    {
        Require(c.Enabled, "connection_disabled");
        return ErpSettingsJson.Read<VaranegarSettings>(c.ProviderSettingsJson);
    }

    private Uri Endpoint(ErpConnection c, string path)
        => endpoints.Relative(endpoints.ValidateBase(c.BaseUrl), path);

    private Func<CancellationToken, Task<ErpSalesWriteResult>> Prepare(ErpConnection c, string path, string body, bool expectDocuments, string query = null)
    {
        var endpoint = Endpoint(c, path);
        if (query != null)
            endpoint = new UriBuilder(endpoint) { Query = query }.Uri;
        return ct => SubmitAsync(c, endpoint, body, expectDocuments, ct);
    }

    private async Task<ErpSalesWriteResult> SubmitAsync(ErpConnection c, Uri endpoint, string body, bool expectDocuments, CancellationToken ct)
    {
        using var doc = await http.PostOnceAsync(c, endpoint, body, ct, "erp_write_outcome_unknown");
        var rows = ReadRows<VaranegarSalesWriteMessage>(doc.RootElement);
        if (rows.Count == 0 || rows.Any(x => x.MessageType != 0 || (x.ResultCode.HasValue && x.ResultCode != 0)))
            return new(false, Array.Empty<ErpSalesWriteDocument>(), "sales_response_requires_review");

        var documents = new List<ErpSalesWriteDocument>();
        if (expectDocuments)
        {
            foreach (var row in rows)
            {
                var number = StringValue(row.ExtraInfo1);
                var idText = StringValue(row.ExtraInfo2);
                var type = StringValue(row.ExtraInfo3);
                if (string.IsNullOrWhiteSpace(number) || number.Length > 100 || number.Any(char.IsControl) ||
                    !int.TryParse(idText, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0 ||
                    string.IsNullOrWhiteSpace(type) || type.Length > 100 || type.Any(char.IsControl))
                    return new(false, Array.Empty<ErpSalesWriteDocument>(), "sales_response_requires_review");
                documents.Add(new ErpSalesWriteDocument(id, number, type));
            }
        }
        return new(true, documents, null);
    }

    private static string StringValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.GetRawText(),
        _ => null
    };

    private static IReadOnlyList<T> ReadRows<T>(JsonElement root) where T : class
    {
        try
        {
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("value", out var value))
                root = value;
            if (root.ValueKind == JsonValueKind.Object)
                return new[] { root.Deserialize<T>(ReadJson) ?? throw new JsonException() };
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() > 10000)
                throw new JsonException();
            return root.EnumerateArray().Select(x => x.Deserialize<T>(ReadJson) ?? throw new JsonException()).ToArray();
        }
        catch (JsonException)
        {
            throw new ErpIntegrationException("invalid_sales_response");
        }
    }

    private static string OrderBody(ErpOrderRequest request, VaranegarSettings settings, bool withInvoice, bool preview)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require(request.ReferenceKey != Guid.Empty, "invalid_order_reference");
        Text(request.ReferenceNo, 20);
        Positive(request.CustomerId);
        Positive(request.StockId, false);
        Positive(request.OrderTypeId, false);
        Positive(request.PaymentUsanceId, false);
        Positive(request.SalesmanId, false);
        Text(request.Comment, 500, false);
        Require(request.Lines != null && request.Lines.Count is >= 1 and <= 100, "invalid_order_lines");
        Require(request.DiscountTypeId == null ||
            (!preview && (withInvoice ? request.DiscountTypeId == 3 : request.DiscountTypeId is >= 2 and <= 6)), "invalid_order_discount_type");
        var date = PersianDate(request.OrderDate);
        var rows = new List<object>();
        foreach (var line in request.Lines)
        {
            ArgumentNullException.ThrowIfNull(line);
            Positive(line.ProductId);
            Positive(line.BatchNoId, false);
            Require(line.Quantity > 0, "invalid_order_quantity");
            Text(line.Comment, 4000, false);
            if (withInvoice)
            {
                Currency(settings.SalesCurrencyCode, request.AmountCurrencyCode);
                Money(line.UnitPrice, true);
                Money(line.Discount1, true);
                Money(line.Discount2, true);
                Money(line.Discount3, true);
                Money(line.Addition1, true);
                Money(line.Addition2, true);
            }
            else
            {
                Require(line.UnitPrice == null && line.Discount1 == null && line.Discount2 == null &&
                    line.Discount3 == null && line.Addition1 == null && line.Addition2 == null, "unexpected_order_amounts");
            }
            if (line.FreightAmount.HasValue)
            {
                Currency(settings.SalesCurrencyCode, request.AmountCurrencyCode);
                Money(line.FreightAmount);
            }
            Require(!preview || (line.BatchNoId == null && line.FreightAmount == null), "unsupported_order_preview_fields");

            rows.Add(new
            {
                request.ReferenceKey,
                request.ReferenceNo,
                OrderDate = date,
                request.StockId,
                request.OrderTypeId,
                request.CustomerId,
                request.PaymentUsanceId,
                request.SalesmanId,
                OrderComment = request.Comment,
                line.ProductId,
                line.BatchNoId,
                line.Quantity,
                ItemComment = line.Comment,
                DisTypeId = withInvoice ? null : request.DiscountTypeId,
                line.FreightAmount,
                line.UnitPrice,
                Dis1Amount = line.Discount1,
                Dis2Amount = line.Discount2,
                Dis3Amount = line.Discount3,
                Add1Amount = line.Addition1,
                Add2Amount = line.Addition2
            });
        }
        return JsonSerializer.Serialize(rows, WriteJson);
    }
}
