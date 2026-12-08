namespace BonakMarket.ERP.Providers.Varanegar;
public sealed class VaranegarSettings
{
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
    /// <summary>Explicit opt-in after verifying the deployed write contract.</summary>
    public bool EnableCustomerWrites { get; set; }
}
