using BonakMarket.ERP.Contracts;

namespace BonakMarket.ERP.Providers.Varanegar;
public sealed class VaranegarSettings
{
    /// <summary>Verified, opt-in catalog application policy. Existing connections default to read-only.</summary>
    public ErpCatalogApplicationSettings CatalogApplication { get; set; } = new();
    /// <summary>Opt-in exact-customer contract pricing policy.</summary>
    public ErpContractPricingSettings ContractPricing { get; set; } = new();
    public string ODataPrefix { get; set; } = "odata/";
    /// <summary>Confirmed source price denomination (IRR or IRT); null until verified with ERP.</summary>
    public string PriceCurrencyCode { get; set; }
    public string ProductsPath { get; set; } = "ThirdPartyProductInfoOData";
    public string PricesPath { get; set; } = "ThirdPartyPriceHistoryOData";
    public string InventoryPath { get; set; } = "ThirdPartyStockProductInfoOData";
    public string CategoriesPath { get; set; } = "ThirdPartyProductGroupInfoOData";
    public string WarehousesPath { get; set; } = "ThirdPartyStockDCListOData";
    /// <summary>OData entity set for customers.</summary>
    public string CustomersPath { get; set; } = "ThirdPartyCustomerListOData";
    /// <summary>Relative create/update endpoint, outside the OData prefix.</summary>
    public string CustomerWritePath { get; set; } = "api/ThirdPartyCustomerAPI/CreateCustomer";
    /// <summary>Relative OData entity set for orders.</summary>
    public string OrdersPath { get; set; } = "ThirdPartyOrderItemFullOData";
    /// <summary>Relative OData entity set for invoices.</summary>
    public string InvoicesPath { get; set; } = "ThirdPartySaleHistoryOData";
    /// <summary>Relative OData entity set for invoicedetails.</summary>
    public string InvoiceDetailsPath { get; set; } = "ThirdPartySaleDetailHistoryOData";
    /// <summary>Relative OData entity set for returnedinvoices.</summary>
    public string ReturnedInvoicesPath { get; set; } = "ThirdPartyRetSaleDetailHistoryOData";
    /// <summary>Relative OData entity set for receipts.</summary>
    public string ReceiptsPath { get; set; } = "ThirdPartyReceiptHistoryOData";
    /// <summary>Relative OData entity set for settlements.</summary>
    public string SettlementsPath { get; set; } = "ThirdPartySettlementOData";
    /// <summary>Relative OData entity set for distributions.</summary>
    public string DistributionsPath { get; set; } = "ThirdPartyDistributionOData";
    /// <summary>Relative sales or treasury endpoint; never an absolute URL.</summary>
    public string OrderWritePath { get; set; } = "api/ThirdPartyOrderAPI/CreateOrder";
    /// <summary>Relative sales or treasury endpoint; never an absolute URL.</summary>
    public string OrderCancelPath { get; set; } = "api/ThirdPartyOrderAPI/CancelOrder";
    /// <summary>Relative sales or treasury endpoint; never an absolute URL.</summary>
    public string OrderPreviewPath { get; set; } = "api/ThirdPartyOrderAPI/PreviewOrder";
    /// <summary>Relative sales or treasury endpoint; never an absolute URL.</summary>
    public string ReceiptWritePath { get; set; } = "api/ThirdPartyReceiptAPI/CreateReceiptSettelment";
    /// <summary>Relative sales or treasury endpoint; never an absolute URL.</summary>
    public string SettlementWritePath { get; set; } = "api/ThirdPartyReceiptAPI/SaleSettelmentSave";
    /// <summary>Relative sales or treasury endpoint; never an absolute URL.</summary>
    public string DistributionWritePath { get; set; } = "api/ThirdPartyDistributionAPI/DistributionSave";
    /// <summary>Relative sales or treasury endpoint; never an absolute URL.</summary>
    public string DistributionExitReportPath { get; set; } = "api/ThirdPartyDistributionAPI/DistributionExitForm";
    /// <summary>Relative sales or treasury endpoint; never an absolute URL.</summary>
    public string StockExitPath { get; set; } = "api/ThirdPartyStockAPI/ExitVocher";
    /// <summary>Verified monetary unit for sales, receipts and settlements (IRR or IRT).</summary>
    public string SalesCurrencyCode { get; set; }
    /// <summary>Opt in only after validating the deployed order write contract.</summary>
    public bool EnableOrderWrites { get; set; }
    /// <summary>Opt in only after validating the deployed treasury write contract.</summary>
    public bool EnableReceiptWrites { get; set; }
    /// <summary>Opt in only after validating the deployed distribution write contract.</summary>
    public bool EnableDistributionWrites { get; set; }
    /// <summary>Opt in after verifying the read-only POST report contracts.</summary>
    public bool EnableSalesReportPosts { get; set; }
    /// <summary>Explicit opt-in after verifying the deployed write contract.</summary>
    public bool EnableCustomerWrites { get; set; }
}
