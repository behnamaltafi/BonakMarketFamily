using Microsoft.AspNetCore.Mvc;
using BonakMarket.Core.Common.Services;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core;
using BonakMarket.Core.Catalog;
using BonakMarket.Core.Checkout.Cart;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Content.Media;
using BonakMarket.Core.Content.Topics;
using BonakMarket.Core.Data;
using BonakMarket.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Stores;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Queries;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Controllers;

[Route("api/storefront/v1")]
[StorefrontPermission(StorefrontPermissions.Catalog)]
public sealed class StorefrontExperienceController(SmartDbContext db, StorefrontRequestContext request,
    IWorkContext work, IStoreContext stores, IMediaService media,
    ShoppingCartSettings cart, OrderSettings orders, RewardPointsSettings rewards, CustomerSettings customers, ICurrencyService currencies, IPaymentService payments) : StorefrontController
{
    [HttpGet("bootstrap"), PublicCatalog]
    public async Task<ActionResult<StorefrontBootstrapDto>> Bootstrap([FromServices] CatalogSettings catalog)
    {
        var store = stores.CurrentStore;
        var language = work.WorkingLanguage;
        var currency = work.WorkingCurrency;
        var primary = currencies.PrimaryCurrency;
        var logo = store.LogoMediaFileId > 0
            ? await media.GetUrlAsync(store.LogoMediaFileId, 400, doFallback: false) : null;
        // Bootstrap is a store capability hint, not a cart-specific eligibility decision.
        bool sqlServer = db.DataProvider.ProviderType == DbSystemType.SqlServer;
        bool nativeCheckout = false;
        bool onlinePayment = false;
        if (sqlServer)
        {
            var providers = await payments.LoadAllPaymentProvidersAsync(onlyEnabled: true, storeId: store.Id);
            foreach (var provider in providers)
            {
                var metadata = provider.Metadata;
                var implementation = provider.Value.GetType().FullName;
                var moduleName = metadata.ModuleDescriptor?.SystemName;
                onlinePayment |= primary.CurrencyCode == "IRR" &&
                    OnlineCheckoutPolicy.IsSupported(metadata.SystemName, implementation, moduleName);
                nativeCheckout |= OfflineCheckoutPolicy.IsSupported(metadata.SystemName, implementation, moduleName);
            }
        }
        nativeCheckout |= onlinePayment;
        return Ok(new StorefrontBootstrapDto(store.Id, store.Name, logo,
            new(language.Id, language.Name, language.LanguageCulture, language.Rtl ? "rtl" : "ltr"),
            new(currency.CurrencyCode, currency.RoundNumDecimals),
            new(primary.CurrencyCode, primary.RoundNumDecimals),
            new(cart.ShowDiscountBox, cart.ShowGiftCardBox, rewards.Enabled, cart.AllowActivatableCartItems,
                orders.ReturnRequestsEnabled, !customers.HideBackInStockSubscriptionsTab,
                nativeCheckout, onlinePayment)
            {
                ShowBestsellersOnHomepage = catalog.ShowBestsellersOnHomepage && catalog.NumberOfBestsellersOnHomepage > 0,
                NumberOfBestsellersOnHomepage = Math.Max(0, catalog.NumberOfBestsellersOnHomepage)
            }));
    }

    // Match public MVC visibility; password-protected topics and widget-only content are not exposed.
    private IQueryable<Topic> Topics() => StorefrontScope.Topics(db, request.Customer, request.StoreId)
        .AsNoTracking();

    [HttpGet("pages"), PublicCatalog]
    public async Task<ActionResult<PageDto<TopicSummaryDto>>> Pages([FromQuery] TopicSearchRequest page, CancellationToken ct)
    {
        // Native GetLocalized falls back to the default when only one language is published.
        var useLocalizedTitle = (CatalogText.Normalize(page.Search).Length > 0 || page.Sort is NameSort.NameAsc or NameSort.NameDesc) &&
            await db.Languages.ApplyStandardFilter().CountAsync(ct) > 1;
        var query = CommerceListQueries.FilterTopics(Topics(), db.LocalizedProperties.AsNoTracking(),
            work.WorkingLanguage.Id, useLocalizedTitle, page);
        var ordered = CommerceListQueries.SortTopics(query, db.LocalizedProperties.AsNoTracking(), work.WorkingLanguage.Id, useLocalizedTitle, page.Sort);
        return Ok(await ordered.PageAsync(page, rows => Task.FromResult(rows.Select(x => new TopicSummaryDto(x.Id, x.SystemName,
            x.GetLocalized(y => y.Title).Value, x.GetLocalized(y => y.Intro).Value)).ToList()), ct));
    }

    [HttpGet("pages/{id:int}"), PublicCatalog]
    public async Task<ActionResult<TopicDetailDto>> Page(int id, CancellationToken ct)
    {
        var topic = await Topics().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (topic == null) return Error(404, "page_not_found");
        return Ok(new TopicDetailDto(topic.Id, topic.SystemName, topic.GetLocalized(x => x.Title).Value,
            topic.GetLocalized(x => x.Intro).Value, topic.GetLocalized(x => x.Body, detectEmptyHtml: true).Value,
            topic.GetLocalized(x => x.MetaTitle).Value, topic.GetLocalized(x => x.MetaDescription).Value));
    }
}
