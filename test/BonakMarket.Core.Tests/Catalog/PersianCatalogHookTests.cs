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
        var fullName = new LocalizedProperty { LanguageId = 1, LocaleKeyGroup = nameof(Category), LocaleKey = nameof(Category.FullName), LocaleValue = "لبنيات ١٠٠" };
        var unknownGroup = new LocalizedProperty { LanguageId = 1, LocaleKeyGroup = "Customer", LocaleKey = "Name", LocaleValue = "علي" };
        foreach (var entity in new[] { unrelated, persian, arabic, fullName, unknownGroup })
        {
            var result = await hook.OnBeforeSaveAsync(new HookedEntity(DbContext.LocalizedProperties.Add(entity)), CancellationToken.None);
            Assert.That(result, Is.EqualTo(HookResult.Ok));
        }

        Assert.Multiple(() =>
        {
            Assert.That(unrelated.LocaleValue, Is.EqualTo("<p>شير</p>"));
            Assert.That(persian.LocaleValue, Is.EqualTo("شیر 100"));
            Assert.That(arabic.LocaleValue, Is.EqualTo("عربي"));
            Assert.That(fullName.LocaleValue, Is.EqualTo("لبنیات 100"));
            Assert.That(unknownGroup.LocaleValue, Is.EqualTo("علي"));
        });
        languages.Verify(x => x.GetAllLanguagesAsync(true, 0, false), Times.Once);
        DbContext.ChangeTracker.Clear();
    }

    [Test]
    public async Task LocalizationHookDoesNotRewriteUnchangedValueAndRefreshesLanguagesAfterBatch()
    {
        DbContext.ChangeTracker.Clear();
        var languages = new Mock<ILanguageService>();
        var firstLanguages = new List<Language> { new() { Id = 1, LanguageCulture = "fa-IR" } };
        var nextLanguages = new List<Language> { new() { Id = 2, LanguageCulture = "fa-IR" } };
        languages.SetupSequence(x => x.GetAllLanguagesAsync(true, 0, false))
            .ReturnsAsync(firstLanguages)
            .ReturnsAsync(nextLanguages);
        var hook = new PersianCatalogLocalizationHook(new Lazy<ILanguageService>(() => languages.Object));

        try
        {
            var historical = new LocalizedProperty
            {
                Id = 123, LanguageId = 1, EntityId = 1, LocaleKeyGroup = nameof(Product),
                LocaleKey = nameof(Product.Name), LocaleValue = "شير"
            };
            DbContext.LocalizedProperties.Attach(historical);
            historical.IsHidden = true;
            DbContext.ChangeTracker.DetectChanges();
            await hook.OnBeforeSaveAsync(new HookedEntity(DbContext.Entry(historical)), CancellationToken.None);

            Assert.That(historical.LocaleValue, Is.EqualTo("شير"));
            languages.Verify(x => x.GetAllLanguagesAsync(true, 0, false), Times.Never);

            historical.LocaleValue = "شير ۹۰۰";
            DbContext.ChangeTracker.DetectChanges();
            await hook.OnBeforeSaveAsync(new HookedEntity(DbContext.Entry(historical)), CancellationToken.None);
            Assert.That(historical.LocaleValue, Is.EqualTo("شیر 900"));

            await hook.OnBeforeSaveCompletedAsync(Array.Empty<IHookedEntity>(), CancellationToken.None);

            var next = new LocalizedProperty
            {
                LanguageId = 2, EntityId = 1, LocaleKeyGroup = nameof(Product),
                LocaleKey = nameof(Product.Name), LocaleValue = "كالا"
            };
            await hook.OnBeforeSaveAsync(new HookedEntity(DbContext.LocalizedProperties.Add(next)), CancellationToken.None);

            Assert.That(next.LocaleValue, Is.EqualTo("کالا"));
            languages.Verify(x => x.GetAllLanguagesAsync(true, 0, false), Times.Exactly(2));
        }
        finally
        {
            DbContext.ChangeTracker.Clear();
        }
    }

    [TestCase("fa", true)]
    [TestCase("FA-ir", true)]
    [TestCase("fa-AF", true)]
    [TestCase("ar-SA", false)]
    [TestCase("en-US", false)]
    [TestCase("farsi", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void PersianCultureUsesLanguageFamily(string culture, bool expected)
        => Assert.That(PersianCatalogLocalizationHook.IsPersianCulture(culture), Is.EqualTo(expected));
}
