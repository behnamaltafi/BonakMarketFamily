using BonakMarket.Core.Catalog.Pricing;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Identity;
using BonakMarket.Core.OutputCache;

namespace BonakMarket.ERP.Services;

/// <summary>Native early pricing extension. Only a verified exact customer rate replaces the line base price.</summary>
[CalculatorUsage(CalculatorTargets.Product, CalculatorOrdering.First)]
public sealed class ErpContractPriceCalculator(ErpContractPriceReader reader, ICurrencyService currencies,
    IDisplayControl displayControl) : IPriceCalculator
{
    /// <inheritdoc />
    public async Task CalculateAsync(CalculatorContext context, CalculatorDelegate next)
    {
        var product = context.Product;
        var customer = context.Options.Customer;
        if (customer != null && customer.Id > 0 && customer.Active && !customer.Deleted && customer.IsRegistered() &&
            currencies.PrimaryCurrency.CurrencyCode == "IRR" && await reader.HasEnabledRouteAsync(CancellationToken.None))
        {
            // Even a native fallback must not become a shared role-based cached response
            // while personalized pricing is enabled.
            displayControl.MarkRequestAsUncacheable();
            if (!Eligible(product, context))
            {
                await next(context);
                return;
            }

            var amount = await reader.GetAmountAsync(product, customer.Id, context.Options.Store.Id,
                context.Options.IsGrossPrice, context.Options.BatchContext.ProductIds, CancellationToken.None);
            // Do not share a personalized price via native output caching.
            if (amount.HasValue &&
                !(await context.Options.BatchContext.Attributes.GetOrLoadAsync(product.Id)).Any() &&
                !(await context.Options.BatchContext.AttributeCombinations.GetOrLoadAsync(product.Id)).Any())
            {
                context.FinalPrice = amount.Value;
                context.RegularPrice = amount.Value;

                // Contract line price is the verified basis, not an additional native item discount.
                // Keep native tax, quantity, currency, rounding, cart/order discounts and totals.
                context.Options.IgnoreOfferPrice = true;
                context.Options.IgnoreTierPrices = true;
                context.Options.IgnoreDiscounts = true;
            }
        }
        await next(context);
    }

    internal static bool Eligible(Product product, CalculatorContext context)
        => product.ProductType == ProductType.SimpleProduct && product.Published && !product.Deleted &&
            !product.IsSystemProduct && !product.IsGiftCard && !product.IsDownload && !product.IsRecurring &&
            !product.IsTaxExempt && !product.CustomerEntersPrice && !product.CallForPrice &&
            product.ParentGroupedProductId == 0 && !product.HasTierPrices && !product.SpecialPrice.HasValue &&
            !product.LowestAttributeCombinationPrice.HasValue && context.BundleItem == null &&
            context.AttributeCombination == null && context.SelectedAttributes.Count == 0;
}
