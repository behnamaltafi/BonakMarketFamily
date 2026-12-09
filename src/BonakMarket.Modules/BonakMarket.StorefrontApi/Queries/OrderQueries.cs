using Microsoft.EntityFrameworkCore;
using BonakMarket.Core;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Shipping;
using BonakMarket.Core.Common;
using BonakMarket.Core.Content.Media;
using BonakMarket.Core.Data;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.StorefrontApi.Queries;

public sealed class OrderQueries(SmartDbContext db, StorefrontRequestContext request, IMediaService media, MediaSettings mediaSettings, IWorkContext work = null, ILocalizationService localization = null)
{
    private IQueryable<Order> Owned() => StorefrontScope.Orders(db, request.Customer, request.StoreId);
    private static IQueryable<OrderDto> Project(IQueryable<Order> query) => query.Select(x => new OrderDto
    {
        Id = x.Id, OrderNumber = x.OrderNumber, CreatedOnUtc = x.CreatedOnUtc, OrderTotal = x.OrderTotal,
        OrderStatusId = x.OrderStatusId, PaymentStatusId = x.PaymentStatusId, ShippingStatusId = x.ShippingStatusId,
        CustomerCurrencyCode = x.CustomerCurrencyCode, CurrencyRate = x.CurrencyRate, PaidDateUtc = x.PaidDateUtc,
        ScheduledDeliveryStartUtc = x.ScheduledDeliveryStartUtc, ScheduledDeliveryEndUtc = x.ScheduledDeliveryEndUtc,
        ScheduledDeliveryTimeZoneId = x.ScheduledDeliveryTimeZoneId,
        ItemCount = x.OrderItems.Count, TotalQuantity = x.OrderItems.Sum(y => (int?)y.Quantity) ?? 0
    });

    public async Task<PageDto<OrderDto>> ListAsync(OrderSearchRequest filter, CancellationToken ct)
    {
        var query = Owned().AsNoTracking().ApplyStatusFilter(
            filter.OrderStatusId.HasValue ? new[] { filter.OrderStatusId.Value } : null,
            filter.PaymentStatusId.HasValue ? new[] { filter.PaymentStatusId.Value } : null,
            filter.ShippingStatusId.HasValue ? new[] { filter.ShippingStatusId.Value } : null);
        query = CommerceListQueries.FilterOrders(query, filter);
        var page = await Project(CommerceListQueries.SortOrders(query, filter.Sort)).PageAsync(filter, ct);
        var ids = page.Items.Select(x => x.Id).ToArray();
        // Select at most four distinct previews per order; no per-order SQL query.
        var allRows = await db.Set<OrderItem>().AsNoTracking().Where(x => ids.Contains(x.OrderId))
            .Select(x => new { x.OrderId, x.ProductId }).Distinct().ToListAsync(ct);
        var rows = allRows.GroupBy(x => x.OrderId).SelectMany(g => g.OrderBy(x => x.ProductId).Take(4)).ToList();
        var previews = await CurrentProductsAsync(rows.Select(x => x.ProductId), ct);
        var grouped = rows.ToLookup(x => x.OrderId);
        foreach (var order in page.Items)
        {
            order.LocalizeStatuses(localization);
            order.OrderTotal = OrderCurrencyDisplay.Create(order.CustomerCurrencyCode, order.CurrencyRate).Amount(order.OrderTotal);
            order.PreviewProducts = grouped[order.Id].OrderBy(x => x.ProductId)
                .Select(x => previews.GetValueOrDefault(x.ProductId) ?? new OrderProductPreviewDto(x.ProductId, null, null)).ToArray();
        }
        return page;
    }

    public async Task<OrderDetailDto> DetailAsync(int id, CancellationToken ct)
    {
        var owned = Owned().AsNoTracking().Where(x => x.Id == id);
        var order = await Project(owned).FirstOrDefaultAsync(ct);
        if (order == null) return null;
        order.LocalizeStatuses(localization);
        var display = OrderCurrencyDisplay.Create(order.CustomerCurrencyCode, order.CurrencyRate);
        order.OrderTotal = display.Amount(order.OrderTotal);
        var entity = await owned.Include(x => x.BillingAddress).ThenInclude(x => x.Country)
            .Include(x => x.BillingAddress).ThenInclude(x => x.StateProvince)
            .Include(x => x.ShippingAddress).ThenInclude(x => x.Country)
            .Include(x => x.ShippingAddress).ThenInclude(x => x.StateProvince)
            .FirstOrDefaultAsync(ct);
        if (entity == null) return null;
        var ids = owned.Select(x => x.Id);
        var items = await db.Set<OrderItem>().AsNoTracking().Where(x => ids.Contains(x.OrderId))
            .OrderBy(x => x.Id)
            .Select(x => new OrderLineDto(x.Id, x.ProductId, x.Quantity, x.UnitPriceInclTax, x.PriceInclTax)
            {
                Sku = x.Sku, AttributeDescriptionHtml = x.AttributeDescription, UnitPriceExclTax = x.UnitPriceExclTax,
                PriceExclTax = x.PriceExclTax, DiscountAmountInclTax = x.DiscountAmountInclTax,
                DiscountAmountExclTax = x.DiscountAmountExclTax, TaxRate = x.TaxRate
            }).ToListAsync(ct);
        var previews = await CurrentProductsAsync(items.Select(x => x.ProductId), ct);
        items = items.Select(x =>
        {
            var item = previews.TryGetValue(x.ProductId, out var product)
                ? x with { CurrentProductName = product.Name, CurrentImageUrl = product.ImageUrl,
                    MediaFileId = product.MediaFileId, ThumbnailUrl = product.ThumbnailUrl,
                    LargeImageUrl = product.LargeImageUrl, OriginalImageUrl = product.OriginalImageUrl } : x;
            return display.Line(item);
        }).ToList();
        order.PreviewProducts = items.Select(x => x.ProductId).Distinct().Take(4)
            .Select(x => previews.GetValueOrDefault(x) ?? new OrderProductPreviewDto(x, null, null)).ToArray();

        var giftAmount = await owned.SelectMany(x => x.GiftCardUsageHistory).SumAsync(x => (decimal?)x.UsedValue, ct) ?? 0m;
        var shipments = await db.Shipments.AsNoTracking().Where(x => ids.Contains(x.OrderId)).OrderBy(x => x.Id)
            .Select(x => new ShipmentDto(x.Id, x.OrderId, x.TrackingNumber, x.TrackingUrl, x.ShippedDateUtc, x.DeliveryDateUtc))
            .ToListAsync(ct);
        var financials = new OrderFinancialsDto(entity.OrderSubtotalInclTax, entity.OrderSubtotalExclTax,
            entity.OrderSubTotalDiscountInclTax, entity.OrderSubTotalDiscountExclTax,
            entity.OrderShippingInclTax, entity.OrderShippingExclTax,
            entity.PaymentMethodAdditionalFeeInclTax, entity.PaymentMethodAdditionalFeeExclTax,
            entity.OrderTax, entity.OrderDiscount, entity.CreditBalance, giftAmount, entity.OrderTotalRounding,
            entity.OrderTotal, entity.RefundedAmount, entity.CustomerCurrencyCode, entity.CurrencyRate);
        return new OrderDetailDto(order, items)
        {
            Financials = display.Financials(financials),
            BillingAddress = MapAddress(entity.BillingAddress), ShippingAddress = MapAddress(entity.ShippingAddress),
            ShippingMethod = entity.ShippingMethod, PaymentMethodSystemName = entity.PaymentMethodSystemName,
            ScheduledDeliveryStartUtc = entity.ScheduledDeliveryStartUtc.HasValue ? CheckoutDeliveryService.Utc(entity.ScheduledDeliveryStartUtc.Value) : null,
            ScheduledDeliveryEndUtc = entity.ScheduledDeliveryEndUtc.HasValue ? CheckoutDeliveryService.Utc(entity.ScheduledDeliveryEndUtc.Value) : null,
            ScheduledDeliveryTimeZoneId = entity.ScheduledDeliveryTimeZoneId,
            CustomerComment = entity.CustomerOrderComment, Shipments = shipments
        };
    }

    private static OrderAddressDto MapAddress(Address address) => address == null ? null :
        new(address.Id, address.FirstName, address.LastName, address.Company, address.Country?.Name,
            address.StateProvince?.Name, address.City, address.Address1, address.Address2,
            address.ZipPostalCode, address.PhoneNumber, address.Email, address.CityId, address.Latitude, address.Longitude);

    private async Task<Dictionary<int, OrderProductPreviewDto>> CurrentProductsAsync(IEnumerable<int> productIds, CancellationToken ct)
    {
        var ids = productIds.Distinct().ToArray();
        var visible = StorefrontScope.Products(db, request.Customer, request.StoreId, forDetail: true)
            .AsNoTracking().Where(x => ids.Contains(x.Id));
        var products = await visible.Select(x => new { x.Id, x.Name, x.Sku }).ToListAsync(ct);
        var visibleIds = products.Select(x => x.Id).ToArray();
        var pictureIds = await CatalogMedia.MainPictureIdsAsync(db, visibleIds, ct);
        var images = await CatalogMedia.ProductImagesAsync(media, pictureIds.Values.Select(x => (int?)x),
            mediaSettings.ProductThumbPictureSize, mediaSettings, ct);
        var labels = await CatalogLocalization.LoadAsync(db, visibleIds, work?.WorkingLanguage?.Id ?? 0,
            nameof(Product), [nameof(Product.Name)], ct);
        var result = new Dictionary<int, OrderProductPreviewDto>();
        foreach (var product in products)
        {
            var image = pictureIds.TryGetValue(product.Id, out var picture) ? images.GetValueOrDefault(picture) : null;
            result.Add(product.Id, new(product.Id,
                CatalogLocalization.ValueOrFallback(labels, product.Id, nameof(Product.Name), product.Name), image?.Url)
            {
                Sku = product.Sku, MediaFileId = image?.MediaFileId, ThumbnailUrl = image?.ThumbnailUrl,
                LargeImageUrl = image?.LargeImageUrl, OriginalImageUrl = image?.OriginalImageUrl
            });
        }
        return result;
    }

    public Task<Order> FindOwnedAsync(int id, CancellationToken ct) => Owned().FirstOrDefaultAsync(x => x.Id == id, ct);
}
