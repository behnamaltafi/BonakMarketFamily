using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using NUnit.Framework;
using Moq;
using BonakMarket.Core.Common;
using BonakMarket.Core.Common.Services;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Catalog.Categories;
using BonakMarket.Core.Catalog.Brands;
using BonakMarket.Core.Catalog.Pricing;
using BonakMarket.Core.Catalog.Search;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Search;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.StorefrontApi.Queries;

namespace BonakMarket.Core.Tests.Platform.Messaging;

/// <summary>Exercises the actual ranking expressions with the SQL Server EF provider.</summary>
[TestFixture]
public sealed class HomeCatalogSqlServerTests
{
    private const string TranslationOnlyConnection = "Server=localhost;Database=BonakMarketTranslationOnly;Integrated Security=True;TrustServerCertificate=True";

    private static RankingSqlContext CreateContext(string connectionString) =>
        new(new DbContextOptionsBuilder<RankingSqlContext>().UseSqlServer(connectionString).Options);

    [Test]
    public void Display_currency_price_bounds_translate_to_sql_server()
    {
        using var db = CreateContext(TranslationOnlyConnection);
        var rial = new Currency { Id = 1, CurrencyCode = "IRR", Rate = 1m };
        var toman = new Currency { Id = 2, CurrencyCode = "IRT", Rate = 0.1m };
        var service = new Mock<ICurrencyService>();
        service.SetupGet(x => x.PrimaryCurrency).Returns(rial);
        service.SetupGet(x => x.PrimaryExchangeCurrency).Returns(rial);
        var filter = new ProductSearchRequest { MinPrice = 100000m, MaxPrice = 150000.1m,
            Sort = CatalogSort.PriceAsc };
        var sql = ProductCatalogQueries.ApplyCatalogPriceAndSort(db.Set<Product>(), filter,
            DateTime.UtcNow, service.Object, toman).Select(x => x.Id).ToQueryString();
        Assert.That(sql, Does.Contain("WHERE"));
        Assert.That(sql, Does.Contain("ORDER BY"));
        Assert.That(sql, Does.Contain("1000000"));
        Assert.That(sql, Does.Contain("1500001"));
    }

    [Test]
    public void BestsellerAndPersonalRankingTranslateToGroupedSqlWithServerPaging()
    {
        using var db = CreateContext(TranslationOnlyConnection);
        var now = new DateTime(2026, 11, 27, 0, 0, 0, DateTimeKind.Utc);
        var visible = db.Set<Product>().AsNoTracking().Where(p => p.Published && !p.Deleted && p.ShowOnHomePage);
        var orders = CatalogPurchaseRanking.EligibleOrders(db.Set<Order>().AsNoTracking(), 1, now.AddDays(-90));
        var lines = CatalogPurchaseRanking.Items(db.Set<OrderItem>().AsNoTracking(), orders);
        var ownedOrders = CatalogPurchaseRanking.EligibleOrders(db.Set<Order>().AsNoTracking().Where(o => o.CustomerId == 7), 1, now.AddDays(-365));
        var ownedLines = CatalogPurchaseRanking.Items(db.Set<OrderItem>().AsNoTracking(), ownedOrders);

        var bestSql = CatalogPurchaseRanking.BestSellers(visible, lines).Skip(5).Take(10).Select(p => p.Id).ToQueryString();
        var frequentSql = CatalogPurchaseRanking.FrequentlyPurchased(visible, ownedLines).Skip(5).Take(10).Select(p => p.Id).ToQueryString();

        foreach (var sql in new[] { bestSql, frequentSql })
        {
            Assert.That(sql, Does.Contain("GROUP BY").IgnoreCase);
            Assert.That(sql, Does.Contain("JOIN").IgnoreCase);
            Assert.That(sql, Does.Contain("ORDER BY").IgnoreCase);
            Assert.That(sql, Does.Contain("OFFSET").IgnoreCase);
            Assert.That(sql, Does.Contain("StoreId").IgnoreCase);
            Assert.That(sql, Does.Contain("ShowOnHomePage").IgnoreCase);
        }
        Assert.That(frequentSql, Does.Contain("DISTINCT").IgnoreCase);
        Assert.That(frequentSql, Does.Contain("CustomerId").IgnoreCase);
    }

    [Test]
    public void CatalogMultiSelectTierAndFeaturedTranslateBeforePaging()
    {
        using var db = CreateContext(TranslationOnlyConnection);
        var visible = db.Set<Category>().Where(x => x.Published);
        var categoryIds = ProductCatalogQueries.SelectedCategoryScope(visible, new[] { 1, 2 }, true);
        var categoryProducts = db.Set<ProductCategory>().Where(x => categoryIds.Contains(x.CategoryId) && !x.IsSystemMapping)
            .Select(x => x.ProductId);
        var tierProducts = ProductCatalogQueries.EligibleTierPrices(db.Set<TierPrice>(), 1, new[] { 7 })
            .Select(x => x.ProductId);
        var products = db.Set<Product>().Where(x => x.Published && x.HasTierPrices &&
            categoryProducts.Contains(x.Id) && tierProducts.Contains(x.Id));
        var sql = products.OrderBy(x => x.Id).Skip(1).Take(5).Select(x => x.Id).ToQueryString();
        Assert.That(sql, Does.Contain("TreePath").IgnoreCase);
        Assert.That(sql, Does.Contain("TierPrice").IgnoreCase);
        Assert.That(sql, Does.Contain("CustomerRoleId").IgnoreCase);
        Assert.That(sql, Does.Contain("OFFSET").IgnoreCase);

        var featured = ProductCatalogData.FeaturedProductIds(db.Set<ProductCategory>(), db.Set<ProductManufacturer>(),
            visible.Select(x => x.Id), db.Set<Manufacturer>().Where(x => x.Published).Select(x => x.Id),
            new[] { 1, 2 }).ToQueryString();
        Assert.That(featured, Does.Contain("UNION").IgnoreCase);
        Assert.That(featured, Does.Contain("IsFeaturedProduct").IgnoreCase);
    }

    [Test]
    public void ProductRecommendationsTranslateWithScopeBeforeLimit()
    {
        using var db = CreateContext(TranslationOnlyConnection);
        var visible = db.Set<Product>().Where(x => x.Published && !x.Deleted);
        var related = ProductRecommendationQueries.Related(visible, db.Set<RelatedProduct>(), 1)
            .Take(10).Select(x => x.Id).ToQueryString();
        var crossSells = ProductRecommendationQueries.CrossSells(visible, db.Set<CrossSellProduct>(),
                visible.Where(x => x.Id == 1).Select(x => x.Id), new[] { 1, 2 })
            .Take(10).Select(x => x.Id).ToQueryString();

        foreach (var sql in new[] { related, crossSells })
        {
            Assert.That(sql, Does.Contain("GROUP BY").IgnoreCase);
            Assert.That(sql, Does.Contain("ORDER BY").IgnoreCase);
            Assert.That(sql, Does.Contain("TOP").IgnoreCase);
            Assert.That(sql, Does.Contain("Published").IgnoreCase);
            Assert.That(sql, Does.Contain("Deleted").IgnoreCase);
        }
    }

    [TestCase(SearchMode.Contains)]
    [TestCase(SearchMode.StartsWith)]
    [TestCase(SearchMode.ExactMatch)]
    public void PersianCatalogSearchTranslatesBeforePaging(SearchMode mode)
    {
        using var db = CreateContext(TranslationOnlyConnection);
        var products = CatalogText.ApplyNormalizedSearch(db.Set<Product>(), db.Set<LocalizedProperty>(),
            "شير كم چرب ٩۰۰", new[] { "name", "sku", "shortdescription" }, mode, 1)
            .OrderBy(x => x.Id).Skip(1).Take(5).Select(x => x.Id).ToQueryString();
        var categories = db.Set<Category>().ApplyCatalogNameSearch("شير", x => x.Name)
            .OrderBy(x => x.Id).Skip(1).Take(5).ToQueryString();
        var brands = CatalogText.WhereNormalizedContains(db.Set<Manufacturer>(), "كاله", x => x.Name)
            .OrderBy(x => x.Id).Skip(1).Take(5).ToQueryString();

        foreach (var sql in new[] { products, categories, brands })
        {
            Assert.That(sql, Does.Contain("REPLACE").IgnoreCase);
            Assert.That(sql, Does.Contain("WHERE").IgnoreCase);
            Assert.That(sql, Does.Contain("OFFSET").IgnoreCase);
        }
        Assert.That(products, Does.Contain("LocalizedProperty").IgnoreCase);
    }

    [Test]
    public async Task ReadOnlyPersianSearchAgainstExplicitTestDatabase()
    {
        var connectionString = Environment.GetEnvironmentVariable("BONAKMARKET_STOREFRONT_TEST_SQLSERVER");
        if (string.IsNullOrWhiteSpace(connectionString))
            Assert.Ignore("Supply an installed, dedicated BonakMarket SQL Server test database explicitly.");

        await using var db = CreateContext(connectionString);
        var products = db.Set<Product>().AsNoTracking().Where(p => p.Published && !p.Deleted);
        var first = await CatalogText.ApplyNormalizedSearch(products, db.Set<LocalizedProperty>(),
            "شير كم چرب ٩۰۰", new[] { "name" }, SearchMode.Contains, 1)
            .OrderBy(x => x.Id).Take(20).Select(x => x.Id).ToListAsync();
        var second = await CatalogText.ApplyNormalizedSearch(products, db.Set<LocalizedProperty>(),
            "شیر کم‌چرب 900", new[] { "name" }, SearchMode.Contains, 1)
            .OrderBy(x => x.Id).Take(20).Select(x => x.Id).ToListAsync();
        Assert.That(first, Is.EqualTo(second));
    }

    [Test]
    public async Task ReadOnlyRankingSmokeAgainstExplicitTestDatabase()
    {
        // Never connects to a server by default and never writes or migrates a database.
        var connectionString = Environment.GetEnvironmentVariable("BONAKMARKET_STOREFRONT_TEST_SQLSERVER");
        if (string.IsNullOrWhiteSpace(connectionString))
            Assert.Ignore("Supply an installed, dedicated BonakMarket SQL Server test database explicitly.");

        await using var db = CreateContext(connectionString);
        var now = DateTime.UtcNow;
        var visible = db.Set<Product>().AsNoTracking().Where(p => p.Published && !p.Deleted);
        var orders = CatalogPurchaseRanking.EligibleOrders(db.Set<Order>().AsNoTracking(), 1, now.AddDays(-90));
        var ownedOrders = CatalogPurchaseRanking.EligibleOrders(db.Set<Order>().AsNoTracking().Where(o => o.CustomerId == 7), 1, now.AddDays(-365));
        var lines = db.Set<OrderItem>().AsNoTracking();
        var bestIds = await CatalogPurchaseRanking.BestSellers(visible, CatalogPurchaseRanking.Items(lines, orders))
            .Take(10).Select(p => p.Id).ToListAsync();
        var frequentIds = await CatalogPurchaseRanking.FrequentlyPurchased(visible, CatalogPurchaseRanking.Items(lines, ownedOrders))
            .Take(10).Select(p => p.Id).ToListAsync();
        Assert.That(bestIds.Distinct().Count(), Is.EqualTo(bestIds.Count));
        Assert.That(frequentIds.Distinct().Count(), Is.EqualTo(frequentIds.Count));
    }

    // Only the columns involved in the ranking are mapped here. This keeps translation isolated from global
    // application DataSettings/EngineContext. Full ACL, mappings and execution plans also need application integration tests.
    private sealed class RankingSqlContext(DbContextOptions<RankingSqlContext> options) : DbContext(options)
    {
        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            configurationBuilder.Conventions.Remove(typeof(RelationshipDiscoveryConvention));
            configurationBuilder.Conventions.Remove(typeof(IndexAttributeConvention));
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Map<Product>(modelBuilder, "Product", nameof(Product.Id), nameof(Product.Published),
                nameof(Product.Deleted), nameof(Product.ShowOnHomePage), nameof(Product.HasTierPrices),
                nameof(Product.Name), nameof(Product.Sku), nameof(Product.ShortDescription),
                nameof(Product.Price), nameof(Product.SpecialPrice), nameof(Product.SpecialPriceStartDateTimeUtc),
                nameof(Product.SpecialPriceEndDateTimeUtc), nameof(Product.CallForPrice), nameof(Product.CustomerEntersPrice));
            Map<RelatedProduct>(modelBuilder, "RelatedProduct", "Id", "ProductId1", "ProductId2", "DisplayOrder");
            Map<CrossSellProduct>(modelBuilder, "CrossSellProduct", "Id", "ProductId1", "ProductId2");
            Map<Category>(modelBuilder, "Category", "Id", "TreePath", "Published", "Name");
            Map<Manufacturer>(modelBuilder, "Manufacturer", "Id", "Published", "Name");
            Map<LocalizedProperty>(modelBuilder, "LocalizedProperty", "Id", "EntityId", "LanguageId", "LocaleKeyGroup", "LocaleKey", "LocaleValue");
            Map<ProductCategory>(modelBuilder, "Product_Category_Mapping", "Id", "ProductId", "CategoryId", "IsFeaturedProduct", "IsSystemMapping");
            Map<ProductManufacturer>(modelBuilder, "Product_Manufacturer_Mapping", "Id", "ProductId", "ManufacturerId", "IsFeaturedProduct");
            Map<TierPrice>(modelBuilder, "TierPrice", "Id", "ProductId", "StoreId", "CustomerRoleId", "Quantity");
            Map<Order>(modelBuilder, "Order", nameof(Order.Id), nameof(Order.Deleted), nameof(Order.StoreId),
                nameof(Order.CustomerId), nameof(Order.CreatedOnUtc), nameof(Order.OrderStatusId), nameof(Order.PaymentStatusId));
            Map<OrderItem>(modelBuilder, "OrderItem", nameof(OrderItem.Id), nameof(OrderItem.OrderId),
                nameof(OrderItem.ProductId), nameof(OrderItem.Quantity), nameof(OrderItem.PriceExclTax));
        }

        private static void Map<TEntity>(ModelBuilder modelBuilder, string table, params string[] included)
            where TEntity : class
        {
            var entity = modelBuilder.Entity<TEntity>();
            var keep = new HashSet<string>(included, StringComparer.Ordinal);
            foreach (var property in typeof(TEntity).GetProperties())
            {
                if (!keep.Contains(property.Name))
                    entity.Ignore(property.Name);
            }
            entity.HasKey("Id");
            entity.ToTable(table);
        }
    }
}
