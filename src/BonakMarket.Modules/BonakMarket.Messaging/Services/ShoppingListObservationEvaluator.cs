using System.Globalization;
using Autofac;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Catalog.Attributes;
using BonakMarket.Core.Catalog.Pricing;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Checkout.Cart;
using BonakMarket.Core.Checkout.ShoppingLists;
using BonakMarket.Core.Common.Configuration;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Security;
using BonakMarket.Data.Caching;

namespace BonakMarket.Messaging.Services;

// Read-only projection of an exact saved selection through native cart validation
// and pricing. Unsupported configurations return unknown, never a zero price.
/// <summary>Evaluates native sellability and comparable prices of saved selections without writes.</summary>
public sealed class ShoppingListObservationEvaluator(ShoppingListEvaluationScope evaluation)
{
    private static readonly ShoppingListObservationSample Unknown = new(null, null, null, null);

    internal async Task<ShoppingListObservationSample> EvaluateAsync(ShoppingListItem item, int customerId, int storeId,
        ShoppingListNotificationPreferences enabled, CancellationToken ct)
        => await evaluation.RunAsync(customerId, storeId,
            (scope, db, customer) => EvaluateCoreAsync(scope, db, customer, item, storeId, enabled, ct), ct) ?? Unknown;

    private static async Task<ShoppingListObservationSample> EvaluateCoreAsync(ILifetimeScope scope, SmartDbContext db,
        Customer customer, ShoppingListItem item, int storeId, ShoppingListNotificationPreferences enabled, CancellationToken ct)
    {
        var permissions = scope.Resolve<IPermissionService>();
        if (!await permissions.AuthorizeAsync(Permissions.Cart.AccessWishlist, customer) ||
            !await permissions.AuthorizeAsync(Permissions.Cart.AccessShoppingCart, customer))
            return Unknown;

        var product = await StockNotificationEligibility.VisibleProducts(db, customer.Id, storeId, DateTime.UtcNow)
            .AsTracking().AsNoCaching().Include(x => x.ProductVariantAttributes)
            .ThenInclude(x => x.ProductVariantAttributeValues).AsSplitQuery()
            .SingleOrDefaultAsync(x => x.Id == item.ProductId, ct);
        if (product == null || !Supports(product, item.Quantity))
            return Unknown;

        var attributes = scope.Resolve<IProductAttributeMaterializer>();
        var selection = await MaterializeAsync(attributes, product, item.VariantSelection);
        if (selection == null)
            return Unknown;

        var cartItem = new ShoppingCartItem
        {
            Customer = customer, CustomerId = customer.Id, StoreId = storeId,
            Product = product, ProductId = product.Id, Quantity = item.Quantity,
            ShoppingCartType = ShoppingCartType.ShoppingCart, RawAttributes = selection.AsJson()
        };
        var validator = scope.Resolve<IShoppingCartValidator>();
        var warnings = new List<string>();
        var combination = await attributes.FindAttributeCombinationAsync(product.Id, selection);
        if ((combination != null && !combination.IsActive) ||
            (product.ManageInventoryMethod == ManageInventoryMethod.ManageStockByAttributes && combination == null) ||
            !await validator.ValidateProductAttributesAsync(cartItem, Array.Empty<OrganizedShoppingCartItem>(), warnings))
            return Unknown;

        // Only a known insufficient native stock level can establish a false baseline.
        // Other validation failures must not later appear as a restock.
        bool insufficientStock = product.ManageInventoryMethod == ManageInventoryMethod.ManageStock &&
                product.BackorderMode == BackorderMode.NoBackorders && product.StockQuantity < item.Quantity ||
            product.ManageInventoryMethod == ManageInventoryMethod.ManageStockByAttributes &&
                !combination.AllowOutOfStockOrders && combination.StockQuantity < item.Quantity;
        if (insufficientStock)
            return new(false, null, null, null);

        var ctx = new AddToCartContext
        {
            Customer = customer, Product = product, StoreId = storeId,
            CartType = ShoppingCartType.ShoppingCart, Quantity = item.Quantity, RawAttributes = cartItem.RawAttributes
        };
        if (!await validator.ValidateAddToCartItemAsync(ctx, cartItem, Array.Empty<OrganizedShoppingCartItem>()))
            return Unknown;

        if ((!enabled.PriceDrop && !enabled.Discount) ||
            !await permissions.AuthorizeAsync(Permissions.Catalog.DisplayPrice, customer))
            return new(true, null, null, null);

        ct.ThrowIfCancellationRequested();
        var prices = scope.Resolve<IPriceCalculationService>();
        var currency = scope.Resolve<ICurrencyService>().PrimaryCurrency;
        var options = prices.CreateDefaultOptions(false, customer, currency);
        options.ApplyPreselectedAttributes = false;
        var price = await prices.CalculatePriceAsync(await prices.CreateCalculationContextAsync(new OrganizedShoppingCartItem(cartItem), options));
        if (price.PricingType != PricingType.Calculated || price.FinalPrice.Currency?.Id != currency.Id || !price.Tax.HasValue)
            return new(true, null, null, null);

        bool? discounted = null;
        if (enabled.Discount)
        {
            discounted = price.AppliedDiscounts.Count > 0 && price.DiscountAmount.Amount > 0;
            if (discounted == false && price.OfferPrice.HasValue)
            {
                // A native offer may actually be more expensive than the normal price.
                // Compare native calculations, not a retail/compare-price marketing label.
                var normalOptions = options.Clone();
                normalOptions.IgnoreOfferPrice = true;
                normalOptions.IgnoreDiscounts = true;
                var normal = await prices.CalculatePriceAsync(await prices.CreateCalculationContextAsync(
                    new OrganizedShoppingCartItem(cartItem), normalOptions));
                discounted = normal.PricingType == PricingType.Calculated && normal.FinalPrice.Currency?.Id == currency.Id
                    ? price.FinalPrice.Amount < normal.FinalPrice.Amount : null;
            }
        }

        var tax = price.Tax.Value;
        var currencySettings = scope.Resolve<CurrencySettings>();
        string basis = ShoppingListSelection.Fingerprint(FormattableString.Invariant(
            $"{currency.Id}|{currency.CurrencyCode}|{currency.RoundNumDecimals}|{currency.RoundOrderItemsEnabled}|{currency.RoundNetPrices}|{currency.RoundUnitPrices}|{currencySettings.RoundOrderItemsEnabled}|{currencySettings.RoundNetPrices}|{currencySettings.RoundUnitPrices}|{options.IsGrossPrice}|{options.TaxInclusive}|{tax.Rate.Rate:G29}|{tax.Rate.TaxCategoryId}|{item.Quantity}|{item.SelectionKey}|{product.QuantityUnitId}"));
        // The persisted amount uses the observation column's precision.
        return new(true, decimal.Round(price.FinalPrice.Amount, 8), discounted, basis);
    }

    private static bool Supports(Product product, int quantity)
    {
        if (product.ProductType != ProductType.SimpleProduct || product.IsGiftCard || product.IsSystemProduct ||
            product.IsDownload || product.IsRecurring || product.CustomerEntersPrice || product.CallForPrice ||
            product.DisableBuyButton || product.DisableWishlistButton || product.RequireOtherProducts ||
            product.ProductVariantAttributes.Any(x => x.IsRequired && !x.IsListTypeAttribute()))
            return false;

        var min = product.GetMinOrderQuantity();
        var allowed = product.ParseAllowedQuantities();
        return quantity >= min && quantity <= Math.Max(min, product.GetMaxOrderQuantity()) &&
            (allowed.Length == 0 || allowed.Contains(quantity));
    }

    private static async Task<ProductVariantAttributeSelection> MaterializeAsync(IProductAttributeMaterializer attributes,
        Product product, string stored)
    {
        var choices = ShoppingListSelection.Decode(stored);
        var query = new ProductVariantQuery();
        foreach (var group in choices.GroupBy(x => x.VariantAttributeId))
        {
            var attribute = product.ProductVariantAttributes.FirstOrDefault(x => x.Id == group.Key);
            if (attribute == null || !attribute.IsListTypeAttribute() || (!attribute.IsMultipleChoice && group.Count() > 1))
                return null;

            foreach (var choice in group)
            {
                var value = attribute.ProductVariantAttributeValues.FirstOrDefault(x => x.Id == choice.ValueId);
                if (value == null || value.ValueType == ProductVariantAttributeValueType.ProductLinkage)
                    return null;
                query.AddVariant(new ProductVariantQueryItem
                {
                    ProductId = product.Id, AttributeId = attribute.ProductAttributeId, VariantAttributeId = attribute.Id,
                    Value = choice.ValueId.ToString(CultureInfo.InvariantCulture)
                });
            }
        }

        var (selection, warnings) = await attributes.CreateAttributeSelectionAsync(query,
            product.ProductVariantAttributes, product.Id, 0, getFilesFromRequest: false);
        return warnings.Count == 0 ? selection : null;
    }
}
