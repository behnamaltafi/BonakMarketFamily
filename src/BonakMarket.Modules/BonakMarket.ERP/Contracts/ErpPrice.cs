using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

public sealed record ErpPrice(string ExternalId, string ProductExternalId,
    decimal? SalePrice, decimal? ConsumerPrice, decimal? ManufacturerPrice,
    string StartDate, string EndDate, string DistributionId, string CustomerId,
    string CustomerCategoryId, string CustomerActivityId, string CustomerLevelId,
    string PaymentTypeId, string PaymentUsanceId, string OrderTypeId,
    string StateId, string CountyId, string AreaId, string MainCustomerTypeId,
    string SubCustomerTypeId, int? RateCode)
{
    public string SourcePriceCurrencyCode { get; init; }
    public ErpRialPrices RialPrices { get; init; }
}
