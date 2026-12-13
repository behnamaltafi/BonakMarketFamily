using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Catalog.Categories;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Content.Media;
using BonakMarket.Core.Data;
using BonakMarket.Core.Security;
using BonakMarket.Core.Stores;
using BonakMarket.StorefrontApi.Configuration;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.Web.Controllers;

namespace BonakMarket.StorefrontApi.Controllers;

public sealed class HomepageAdminController(ISettingFactory settings, IStoreContext stores, SmartDbContext db,
    IMediaService media) : AdminController
{
    [HttpGet, Permission(Permissions.Configuration.Setting.Read)]
    public async Task<IActionResult> Configure(int? storeId)
    {
        int id = storeId ?? stores.CurrentStore.Id;
        if (stores.GetStoreById(id) == null)
        {
            return NotFound();
        }

        var config = await settings.LoadSettingsAsync<HomepageLayoutSettings>(id);
        if (!HomepageLayoutPolicy.TryRead(config.LayoutJson, out var sections))
        {
            NotifyError(T("Plugins.StorefrontApi.Home.InvalidLayout"));
        }

        var model = new HomepageConfigurationModel { StoreId = id, Sections = sections };
        Populate(model);
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(Permissions.Configuration.Setting.Update)]
    public async Task<IActionResult> Configure(HomepageConfigurationModel model, CancellationToken ct)
    {
        if (stores.GetStoreById(model.StoreId) == null)
        {
            return NotFound();
        }

        if (!HomepageLayoutPolicy.IsValid(model.Sections))
        {
            ModelState.AddModelError("", T("Plugins.StorefrontApi.Home.InvalidLayout").Value);
            // A malformed collection must not be rendered as an unbounded form.
            if (model.Sections?.Count != HomepageLayoutPolicy.SectionCount ||
                model.Sections.Any(x => x == null || x.Banners?.Count != HomepageLayoutPolicy.BannerCount ||
                    x.Banners.Any(b => b == null)))
            {
                ModelState.Clear();
                ModelState.AddModelError("", T("Plugins.StorefrontApi.Home.InvalidLayout").Value);
                model.Sections = HomepageLayoutPolicy.Empty();
            }
        }

        if (ModelState.IsValid)
        {
            await ValidateReferencesAsync(model, ct);
        }

        if (!ModelState.IsValid)
        {
            Populate(model);
            return View(model);
        }

        // Save a fresh instance, not the native cached settings object.
        await settings.SaveSettingsAsync(new HomepageLayoutSettings
            { LayoutJson = HomepageLayoutPolicy.Serialize(model.Sections) }, model.StoreId);
        NotifySuccess(T("Admin.Common.DataSuccessfullySaved"));
        return RedirectToAction(nameof(Configure), new { storeId = model.StoreId });
    }

    private void Populate(HomepageConfigurationModel model)
    {
        model.Stores = stores.GetAllStores().OrderBy(x => x.Id)
            .Select(x => new SelectListItem(x.Name, x.Id.ToString())).ToList();
        model.Kinds = Enum.GetValues<HomepageSectionKind>()
            .Select(x => new SelectListItem(T("Plugins.StorefrontApi.Home.Kind." + x).Value, x.ToString())).ToList();
    }

    private async Task ValidateReferencesAsync(HomepageConfigurationModel model, CancellationToken ct)
    {
        var productIds = new HashSet<int>();
        var categoryIds = new HashSet<int>();
        var imageIds = new HashSet<int>();
        foreach (var row in model.Sections)
        {
            if (row.Kind == HomepageSectionKind.CuratedProducts &&
                HomepageLayoutPolicy.TryProductIds(row.ProductIds, out var ids))
            {
                productIds.UnionWith(ids);
            }

            if (row.Kind != HomepageSectionKind.Banners)
            {
                continue;
            }

            foreach (var banner in row.Banners.Where(x => x.ImageId > 0))
            {
                imageIds.Add(banner.ImageId.Value);
                if (banner.TargetProductId > 0) productIds.Add(banner.TargetProductId.Value);
                if (banner.TargetCategoryId > 0) categoryIds.Add(banner.TargetCategoryId.Value);
            }
        }

        var files = await HomepageBannerMedia.LoadAsync(media, imageIds, ct);
        if (files.Count != imageIds.Count)
        {
            ModelState.AddModelError("", T("Plugins.StorefrontApi.Home.InvalidImage").Value);
        }

        // Admin selections may be scheduled or restricted. Public output rechecks actual customer and store visibility.
        if (productIds.Count > 0 && await db.Set<Product>().AsNoTracking()
            .CountAsync(x => productIds.Contains(x.Id) && !x.Deleted, ct) != productIds.Count)
        {
            ModelState.AddModelError("", T("Plugins.StorefrontApi.Home.InvalidProduct").Value);
        }

        if (categoryIds.Count > 0 && await db.Set<Category>().AsNoTracking()
            .CountAsync(x => categoryIds.Contains(x.Id) && !x.Deleted, ct) != categoryIds.Count)
        {
            ModelState.AddModelError("", T("Plugins.StorefrontApi.Home.InvalidCategory").Value);
        }
    }
}
