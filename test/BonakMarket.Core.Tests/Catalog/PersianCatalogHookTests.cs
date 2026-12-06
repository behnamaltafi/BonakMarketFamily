using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using NUnit.Framework;
using BonakMarket.Core.Catalog.Attributes;
using BonakMarket.Core.Catalog.Brands;
using BonakMarket.Core.Catalog.Categories;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Localization;
using BonakMarket.Data.Hooks;

namespace BonakMarket.Core.Tests.Catalog;

[TestFixture]
public class PersianCatalogHookTests : ServiceTestBase
{
    [Test]
    public async Task ProductSaveNormalizesNameButNotIdentifiers()
    {
        DbContext.ChangeTracker.Clear();
        var product = new Product { Name = "شير ٩۰۰", Sku = "ك-۱۲۳", Gtin = "۱۲۳۴۵" };
        var entry = new HookedEntity(DbContext.Products.Add(product));
        var hook = new ProductHook(DbContext, null, null);

        await hook.OnBeforeSaveAsync(entry, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(product.Name, Is.EqualTo("شیر 900"));
            Assert.That(product.Sku, Is.EqualTo("ك-۱۲۳"));
            Assert.That(product.Gtin, Is.EqualTo("۱۲۳۴۵"));
        });
        DbContext.ChangeTracker.Clear();
    }

    [Test]
    public async Task ProductUnrelatedUpdateDoesNotRewriteHistoricalName()
    {
        DbContext.ChangeTracker.Clear();
        var product = new Product { Id = 123, Name = "شير", Published = false };
        DbContext.Products.Attach(product);
        product.Published = true;
        DbContext.ChangeTracker.DetectChanges();
        var hook = new ProductHook(DbContext, null, null);

        await hook.OnBeforeSaveAsync(new HookedEntity(DbContext.Entry(product)), CancellationToken.None);

        Assert.That(product.Name, Is.EqualTo("شير"));
        DbContext.ChangeTracker.Clear();
    }

    [Test]
    public async Task CategoryBrandAndAttributeHooksReuseCanonicalPolicy()
    {
        DbContext.ChangeTracker.Clear();
        var category = new Category { Name = "لبنيات", FullName = "لبنيات ١٠٠" };
        var brand = new Manufacturer { Name = "كاله" };
        var attribute = new ProductAttribute { Name = "رنگ كالا" };
        var tag = new ProductTag { Name = "شير" };

        await new CategoryHook(DbContext, null).OnBeforeSaveAsync(new HookedEntity(DbContext.Categories.Add(category)), CancellationToken.None);
        await new ManufacturerHook(DbContext).OnBeforeSaveAsync(new HookedEntity(DbContext.Manufacturers.Add(brand)), CancellationToken.None);
        await ((IDbSaveHook)new ProductAttributeNameHook()).OnBeforeSaveAsync(new HookedEntity(DbContext.Set<ProductAttribute>().Add(attribute)), CancellationToken.None);
        await ((IDbSaveHook)new ProductTagNameHook()).OnBeforeSaveAsync(new HookedEntity(DbContext.Set<ProductTag>().Add(tag)), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(category.Name, Is.EqualTo("لبنیات"));
            Assert.That(category.FullName, Is.EqualTo("لبنیات 100"));
            Assert.That(brand.Name, Is.EqualTo("کاله"));
            Assert.That(attribute.Name, Is.EqualTo("رنگ کالا"));
            Assert.That(tag.Name, Is.EqualTo("شیر"));
        });
        DbContext.ChangeTracker.Clear();
    }

    [Test]
    public async Task LocalizationHookOnlyNormalizesPersianCatalogNamesAndLooksUpLanguagesOnce()
    {
        DbContext.ChangeTracker.Clear();
        var languages = new Mock<ILanguageService>();
        languages.Setup(x => x.GetAllLanguagesAsync(true, 0, false)).ReturnsAsync(new List<Language>
        {
            new() { Id = 1, LanguageCulture = "fa-IR" },
            new() { Id = 2, LanguageCulture = "ar-SA" }
        });

        var hook = new PersianCatalogLocalizationHook(new Lazy<ILanguageService>(() => languages.Object));
        var unrelated = new LocalizedProperty { LanguageId = 1, LocaleKeyGroup = nameof(Product), LocaleKey = "FullDescription", LocaleValue = "<p>شير</p>" };
        var persian = new LocalizedProperty { LanguageId = 1, LocaleKeyGroup = nameof(Product), LocaleKey = "Name", LocaleValue = "شير ١٠٠" };
        var arabic = new LocalizedProperty { LanguageId = 2, LocaleKeyGroup = nameof(Product), LocaleKey = "Name", LocaleValue = "عربي" };
        foreach (var entity in new[] { unrelated, persian, arabic })
        {
            var result = await hook.OnBeforeSaveAsync(new HookedEntity(DbContext.LocalizedProperties.Add(entity)), CancellationToken.None);
            Assert.That(result, Is.EqualTo(HookResult.Ok));
        }

        Assert.Multiple(() =>
        {
            Assert.That(unrelated.LocaleValue, Is.EqualTo("<p>شير</p>"));
            Assert.That(persian.LocaleValue, Is.EqualTo("شیر 100"));
            Assert.That(arabic.LocaleValue, Is.EqualTo("عربي"));
        });
        languages.Verify(x => x.GetAllLanguagesAsync(true, 0, false), Times.Once);
        DbContext.ChangeTracker.Clear();
    }
}
