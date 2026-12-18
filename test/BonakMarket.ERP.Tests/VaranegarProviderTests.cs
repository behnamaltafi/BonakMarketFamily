using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using BonakMarket.ERP.Authentication;
using BonakMarket.ERP.Infrastructure;
using NUnit.Framework;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Providers.Varanegar;
using BonakMarket.ERP.Services;

namespace BonakMarket.Core.Tests.ERP;

[TestFixture]
public class VaranegarProviderTests
{
    private static ErpConnection Connection() => new()
    {
        BaseUrl = "https://erp.example.test/thirdparty/",
        Enabled = true,
        AuthenticationType = "None"
    };

    [Test]
    public void Catalog_application_capability_resolves_without_enabling_writes()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("""{"value":[]}"""));
        var provider = Provider(handler);
        var resolver = new ErpProviderResolver(new IErpProvider[] { provider });
        Assert.That(resolver.Supports("Varanegar", typeof(IErpCatalogApplicationProvider)), Is.True);
        Assert.That(resolver.Resolve<IErpCatalogApplicationProvider>("Varanegar"), Is.SameAs(provider));

        var connection = Connection();
        connection.ProviderSettingsJson = provider.DefaultSettingsJson;
        var settings = resolver.Resolve<IErpCatalogApplicationProvider>("Varanegar").GetApplicationSettings(connection);
        Assert.Multiple(() =>
        {
            Assert.That(settings.EnablePublicPriceSync, Is.False);
            Assert.That(settings.EnableDraftStockSync, Is.False);
            Assert.That(settings.EnableLiveStockSync, Is.False);
            Assert.That(handler.Requests, Is.Empty);
        });
    }

    [Test]
    public async Task Product_mapping_preserves_identity_units_and_activity()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("""
            {"value":[{"Id":125,"GoodsCode":"00125","GoodsName":"Oil","NoSaleFlag":1,"NoStockFlag":0,"CartonType":12,"SalePrice":1000,"UserPrice":1200}]}
            """));
        var provider = Provider(handler);
        var page = await provider.GetProductsAsync(Connection(), 20, 10, CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(page.Items[0].ExternalId, Is.EqualTo("125"));
            Assert.That(page.Items[0].Sku, Is.EqualTo("00125"));
            Assert.That(page.Items[0].ActiveForSale, Is.False);
            Assert.That(page.Items[0].ActiveForStock, Is.True);
            Assert.That(page.Items[0].UnitsPerPack, Is.EqualTo(12m));
            Assert.That(page.Items[0].PublicSalePrice, Is.EqualTo(1000m));
            Assert.That(page.Items[0].SourcePriceCurrencyCode, Is.Null);
            Assert.That(page.Items[0].RialPrices, Is.Null);
            Assert.That(handler.Requests[0].AbsolutePath, Does.EndWith("/odata/ThirdPartyProductInfoOData"));
            Assert.That(handler.Requests[0].Query, Does.Contain("$skip=20"));
        });
    }

    [TestCase("IRR", 1000, 1200)]
    [TestCase("IRT", 10000, 12000)]
    public async Task Configured_currency_normalizes_all_price_feeds_without_overwriting_raw_values(
        string code, int expectedSale, int expectedConsumer)
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("""
            {"value":[{"Id":1,"GoodsRef":125,"GoodsCode":"00125","GoodsName":"Oil","NoSaleFlag":0,"NoStockFlag":0,
            "SalePrice":1000,"UserPrice":1200,"ManufacturerPrice":-1,"Tax":9,"Charge":2,
            "StockDCRef":0,"OnHandQty":12.5,"IsBatch":false}]}
            """));
        var connection = Connection();
        connection.ProviderSettingsJson = ErpSettingsJson.Write(new VaranegarSettings { PriceCurrencyCode = code });
        var provider = Provider(handler);
        var product = (await provider.GetProductsAsync(connection, 0, 10, CancellationToken.None)).Items[0];
        var price = (await provider.GetPricesAsync(connection, 0, 10, CancellationToken.None)).Items[0];
        var stock = (await provider.GetInventoryAsync(connection, 0, 10, CancellationToken.None)).Items[0];

        Assert.That(product.SourcePriceCurrencyCode, Is.EqualTo(code));
        Assert.That(product.PublicSalePrice, Is.EqualTo(1000m));
        Assert.That(product.ConsumerPrice, Is.EqualTo(1200m));
        Assert.That(product.Tax, Is.EqualTo(9m));
        Assert.That(product.Charge, Is.EqualTo(2m));
        Assert.That(product.RialPrices, Is.EqualTo(new ErpRialPrices(expectedSale, expectedConsumer, null)));
        Assert.That(price.SourcePriceCurrencyCode, Is.EqualTo(code));
        Assert.That(price.SalePrice, Is.EqualTo(1000m));
        Assert.That(price.RialPrices, Is.EqualTo(product.RialPrices));
        Assert.That(stock.SourcePriceCurrencyCode, Is.EqualTo(code));
        Assert.That(stock.AvailableQuantity, Is.EqualTo(12.5m));
        Assert.That(stock.RialPrices, Is.EqualTo(new ErpRialPrices(expectedSale, null, null)));
        using var snapshot = JsonDocument.Parse(JsonSerializer.Serialize(product));
        Assert.That(snapshot.RootElement.GetProperty("RialPrices").GetProperty("CurrencyCode").GetString(), Is.EqualTo("IRR"));
    }

    [Test]
    public void Invalid_price_currency_is_rejected_before_http()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("""{"value":[]}"""));
        var connection = Connection();
        connection.ProviderSettingsJson = ErpSettingsJson.Write(new VaranegarSettings { PriceCurrencyCode = "USD" });
        var provider = Provider(handler);
        Assert.That(Assert.Throws<ErpIntegrationException>(() => provider.Validate(connection)).Code,
            Is.EqualTo("invalid_price_currency_code"));
        var exception = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await provider.GetProductsAsync(connection, 0, 10, CancellationToken.None));
        Assert.That(exception.Code, Is.EqualTo("invalid_price_currency_code"));
        Assert.That(handler.Requests, Is.Empty);
    }

    [Test]
    public void Rial_conversion_preserves_precision_and_rejects_overflow()
    {
        Assert.That(VaranegarPriceCurrency.Normalize("IRT", 1000.1m, 0m, null),
            Is.EqualTo(new ErpRialPrices(10001m, 0m, null)));
        Assert.That(VaranegarPriceCurrency.Normalize(null, 1000m, 0m, null), Is.Null);
        Assert.That(Assert.Throws<ErpIntegrationException>(() =>
            VaranegarPriceCurrency.Normalize("IRT", decimal.MaxValue, null, null)).Code,
            Is.EqualTo("price_currency_overflow"));
    }

    [Test]
    public async Task Stock_aggregate_and_negative_price_are_not_misinterpreted()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("""
            {"value":[{"Id":1,"GoodsRef":125,"StockDCRef":0,"OnHandQty":12.5,"CartonType":6,"IsBatch":true,"SalePrice":-1}]}
            """));
        var page = await Provider(handler).GetInventoryAsync(Connection(), 0, 10, CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(page.Items[0].WarehouseId, Is.Null);
            Assert.That(page.Items[0].IsAggregate, Is.True);
            Assert.That(page.Items[0].AvailableQuantity, Is.EqualTo(12.5m));
            Assert.That(page.Items[0].PublicSalePrice, Is.Null);
            Assert.That(page.Items[0].IsBatch, Is.True);
        });
    }

    [Test]
    public async Task Contract_price_retains_customer_distribution_and_payment_scope()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("""
            {"value":[{"Id":1,"GoodsRef":125,"CustRef":15,"DCRef":2,"PaymentTypeRef":3,"Code":4,"SalePrice":123,"StartDate":"1402/01/01"}]}
            """));
        var page = await Provider(handler).GetPricesAsync(Connection(), 0, 10, CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(page.Items[0].CustomerId, Is.EqualTo("15"));
            Assert.That(page.Items[0].DistributionId, Is.EqualTo("2"));
            Assert.That(page.Items[0].PaymentTypeId, Is.EqualTo("3"));
            Assert.That(page.Items[0].StartDate, Is.EqualTo("1402/01/01"));
        });
    }

    [Test]
    public async Task Exact_contract_price_read_filters_product_and_normalizes_currency()
    {
        var connection = ContractConnection();
        using var handler = new ErpTestHttpHandler(_ => Reply("""
            {"value":[{"Id":1,"GoodsRef":125,"CustRef":15,"SalePrice":123,"StartDate":"1405/01/01","EndDate":"1405/12/29"}]}
            """));
        var rows = await Provider(handler).GetProductPricesAsync(connection, "125", CancellationToken.None);
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(rows[0].CustomerId, Is.EqualTo("15"));
        Assert.That(rows[0].RialPrices.SalePrice, Is.EqualTo(1230m));
        Assert.That(Uri.UnescapeDataString(handler.Requests[0].Query), Does.Contain("GoodsRef eq 125"));
    }

    [Test]
    public void Exact_contract_price_read_rejects_wrong_product()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("""
            {"value":[{"Id":1,"GoodsRef":126,"CustRef":15,"SalePrice":123}]}
            """));
        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await Provider(handler).GetProductPricesAsync(ContractConnection(), "125", CancellationToken.None));
        Assert.That(error.Code, Is.EqualTo("erp_contract_price_feed_invalid"));
    }

    private static ErpConnection ContractConnection()
    {
        var connection = Connection();
        connection.ProviderSettingsJson = ErpSettingsJson.Write(new VaranegarSettings
        {
            PriceCurrencyCode = "IRT",
            CatalogApplication = new ErpCatalogApplicationSettings { NativeSmallestUnitId = 1, ErpSmallestUnitName = "unit" },
            ContractPricing = new ErpContractPricingSettings
            {
                Enabled = true, StoreId = 1, SemanticsVerified = true, NativeFallbackApproved = true,
                IncludesTax = false, DateCalendar = "Persian", BusinessTimeZone = "Asia/Tehran"
            }
        });
        return connection;
    }

    [Test]
    public void Cross_origin_next_link_is_rejected_before_sending()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("""
            {"value":[],"@odata.nextLink":"https://other.example.test/steal"}
            """));
        var exception = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await Provider(handler).GetProductsAsync(Connection(), 0, 10, CancellationToken.None));
        Assert.That(exception.Code, Is.EqualTo("unexpected_destination"));
        Assert.That(handler.Requests, Has.Count.EqualTo(1));
    }

    [TestCase("{\"value\":{},\"@odata.nextLink\":\"?page=2\"}", "unexpected_odata_envelope")]
    [TestCase("{\"value\":[null]}", "invalid_row")]
    [TestCase("{\"value\":[],\"@odata.nextLink\":123}", "invalid_next_link")]
    [TestCase("{\"value\":[{},{}]}", "page_limit_exceeded")]
    public void Invalid_odata_page_is_rejected_before_another_request(string body, string expectedCode)
    {
        using var handler = new ErpTestHttpHandler(_ => Reply(body));
        var exception = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await Provider(handler).GetProductsAsync(Connection(), 0, 1, CancellationToken.None));
        Assert.That(exception.Code, Is.EqualTo(expectedCode));
        Assert.That(handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public void Missing_stock_quantity_does_not_become_zero()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("""
            {"value":[{"Id":1,"GoodsRef":125,"StockDCRef":0,"IsBatch":false}]}
            """));
        var exception = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await Provider(handler).GetInventoryAsync(Connection(), 0, 10, CancellationToken.None));
        Assert.That(exception.Code, Is.EqualTo("missing_quantity"));
    }

    [Test]
    public async Task Login_uses_configured_body_and_authorizes_read_without_persisting_token()
    {
        var secrets = new ErpSecrets(new EphemeralDataProtectionProvider());
        var c = Connection();
        c.AuthenticationType = "VaranegarLogin";
        c.AuthenticationSettingsJson = ErpSettingsJson.Write(new VaranegarAuthenticationSettings { AccYear = 1405, CenterId = 1 });
        c.EncryptedAuthenticationSettings = secrets.Protect(ErpSettingsJson.Write(new ErpUsernamePassword { Username = "sample", Password = "secret" }));
        var received = false;
        using var handler = new ErpTestHttpHandler(request =>
        {
            if (request.Method == HttpMethod.Post)
                return Reply("{\"token\":\"test-token\",\"expiresAt\":\"2099-01-01T00:00:00.4458911+03:30\"}");
            received = request.Headers.Authorization?.ToString() == "Bearer test-token";
            return Reply("{\"value\":[]}");
        });
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var provider = Provider(handler, secrets, memory);
        await provider.GetProductsAsync(c, 0, 10, CancellationToken.None);
        await provider.GetProductsAsync(c, 0, 10, CancellationToken.None);
        Assert.That(received, Is.True);
        Assert.That(handler.Requests, Has.Count.EqualTo(3));
        Assert.That(handler.Requests[0].AbsolutePath, Does.EndWith("/api/auth/login"));
        using var requestBody = JsonDocument.Parse(handler.Bodies[0]);
        var json = requestBody.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(json.GetProperty("username").GetString(), Is.EqualTo("sample"));
            Assert.That(json.GetProperty("password").GetString(), Is.EqualTo("secret"));
            Assert.That(json.GetProperty("rememberMe").ValueKind, Is.EqualTo(JsonValueKind.False));
            Assert.That(json.GetProperty("accYear").ValueKind, Is.EqualTo(JsonValueKind.Number));
            Assert.That(json.GetProperty("accYear").GetInt32(), Is.EqualTo(1405));
            Assert.That(json.GetProperty("centerId").ValueKind, Is.EqualTo(JsonValueKind.Number));
            Assert.That(json.GetProperty("centerId").GetInt32(), Is.EqualTo(1));
        });
    }

    [TestCase("accYear", "centerId")]
    [TestCase("legacyYear", "legacyCenter")]
    public async Task Existing_login_options_preserve_wire_names_with_numeric_values(string yearField, string centerField)
    {
        var secrets = new ErpSecrets(new EphemeralDataProtectionProvider());
        var c = Connection();
        c.AuthenticationType = "VaranegarLogin";
        c.AuthenticationSettingsJson = ErpSettingsJson.Write(new VaranegarAuthenticationSettings
        {
            UsernameField = "username",
            PasswordField = "password",
            FiscalYearField = yearField,
            FiscalYear = "1405",
            DistributionCenterField = centerField,
            DistributionCenterId = "1",
            RememberMe = true
        });
        c.EncryptedAuthenticationSettings = secrets.Protect(ErpSettingsJson.Write(new ErpUsernamePassword { Username = "user", Password = "password" }));
        using var handler = new ErpTestHttpHandler(request => request.Method == HttpMethod.Post
            ? Reply("{\"token\":\"test-token\",\"expiresAt\":\"2099-01-01T00:00:00+03:30\"}")
            : Reply("{\"value\":[]}"));
        using var memory = new MemoryCache(new MemoryCacheOptions());

        await Provider(handler, secrets, memory).GetProductsAsync(c, 0, 10, CancellationToken.None);

        using var document = JsonDocument.Parse(handler.Bodies[0]);
        var json = document.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(json.GetProperty(yearField).GetInt32(), Is.EqualTo(1405));
            Assert.That(json.GetProperty(centerField).GetInt32(), Is.EqualTo(1));
            Assert.That(json.GetProperty("rememberMe").GetBoolean(), Is.True);
        });
    }

    [TestCase("{}", "login_context_not_configured")]
    [TestCase("{\"AccYear\":1405}", "login_context_not_configured")]
    [TestCase("{\"AccYear\":1405,\"CenterId\":0}", "invalid_login_context")]
    [TestCase("{\"FiscalYear\":\"invalid\",\"CenterId\":1}", "invalid_login_context")]
    [TestCase("{\"AccYear\":1405,\"FiscalYear\":\"1404\",\"CenterId\":1}", "invalid_login_context")]
    [TestCase("{\"AccYear\":1405,\"CenterId\":1,\"UsernameField\":\"rememberMe\"}", "invalid_login_field")]
    public void Invalid_login_options_are_rejected_before_http(string settings, string expectedError)
    {
        var secrets = new ErpSecrets(new EphemeralDataProtectionProvider());
        var c = Connection();
        c.AuthenticationType = "VaranegarLogin";
        c.AuthenticationSettingsJson = settings;
        c.EncryptedAuthenticationSettings = secrets.Protect(ErpSettingsJson.Write(new ErpUsernamePassword { Username = "user", Password = "password" }));
        using var handler = new ErpTestHttpHandler(_ => Reply("{}"));
        using var memory = new MemoryCache(new MemoryCacheOptions());

        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await Provider(handler, secrets, memory).GetProductsAsync(c, 0, 10, CancellationToken.None));

        Assert.That(error.Code, Is.EqualTo(expectedError));
        Assert.That(handler.Requests, Is.Empty);
    }

    [Test]
    public async Task Legacy_encrypted_raw_payload_is_preserved()
    {
        const string payload = "{\"username\":\"user\",\"password\":\"password\",\"rememberMe\":false,\"accYear\":1405,\"centerId\":1}";
        var secrets = new ErpSecrets(new EphemeralDataProtectionProvider());
        var c = Connection();
        c.AuthenticationType = "VaranegarLogin";
        c.LegacyLoginPayload = true;
        c.AuthenticationSettingsJson = "{}";
        c.EncryptedAuthenticationSettings = secrets.Protect(payload);
        using var handler = new ErpTestHttpHandler(request => request.Method == HttpMethod.Post
            ? Reply("{\"token\":\"test-token\",\"expiresAt\":\"2099-01-01T00:00:00Z\"}")
            : Reply("{\"value\":[]}"));
        using var memory = new MemoryCache(new MemoryCacheOptions());

        await Provider(handler, secrets, memory).GetProductsAsync(c, 0, 10, CancellationToken.None);

        Assert.That(handler.Bodies[0], Is.EqualTo(payload));
    }

    [Test]
    public async Task Unauthorized_read_refreshes_token_once()
    {
        var secrets = new ErpSecrets(new EphemeralDataProtectionProvider());
        var c = Connection();
        c.AuthenticationType = "VaranegarLogin";
        c.AuthenticationSettingsJson = ErpSettingsJson.Write(new VaranegarAuthenticationSettings { AccYear = 1405, CenterId = 1 });
        c.EncryptedAuthenticationSettings = secrets.Protect(ErpSettingsJson.Write(new ErpUsernamePassword { Username = "user", Password = "password" }));
        var logins = 0;
        var reads = 0;
        using var handler = new ErpTestHttpHandler(request =>
        {
            if (request.Method == HttpMethod.Post)
            {
                logins++;
                return Reply("{\"Token\":\"token-" + logins + "\",\"expiresAt\":\"2099-01-01T00:00:00Z\"}");
            }
            reads++;
            if (reads == 1) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            Assert.That(request.Headers.Authorization?.ToString(), Is.EqualTo("Bearer token-2"));
            return Reply("{\"value\":[]}");
        });
        using var memory = new MemoryCache(new MemoryCacheOptions());
        await Provider(handler, secrets, memory).GetProductsAsync(c, 0, 10, CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(logins, Is.EqualTo(2));
            Assert.That(reads, Is.EqualTo(2));
        });
    }

    [Test]
    public void Unauthorized_read_never_replays_more_than_once()
    {
        var secrets = new ErpSecrets(new EphemeralDataProtectionProvider());
        var c = Connection();
        c.AuthenticationType = "VaranegarLogin";
        c.AuthenticationSettingsJson = ErpSettingsJson.Write(new VaranegarAuthenticationSettings { AccYear = 1405, CenterId = 1 });
        c.EncryptedAuthenticationSettings = secrets.Protect(ErpSettingsJson.Write(new ErpUsernamePassword { Username = "user", Password = "password" }));
        using var handler = new ErpTestHttpHandler(request => request.Method == HttpMethod.Post
            ? Reply("{\"Token\":\"test-token\",\"expiresAt\":\"2099-01-01T00:00:00Z\"}")
            : new HttpResponseMessage(HttpStatusCode.Unauthorized));
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await Provider(handler, secrets, memory).GetProductsAsync(c, 0, 10, CancellationToken.None));
        Assert.That(error.Code, Is.EqualTo("http_401"));
        Assert.That(handler.Requests, Has.Count.EqualTo(4));
    }

    [Test]
    public async Task Connection_settings_version_invalidates_cached_token()
    {
        var secrets = new ErpSecrets(new EphemeralDataProtectionProvider());
        var c = Connection();
        c.AuthenticationType = "VaranegarLogin";
        c.AuthenticationSettingsJson = ErpSettingsJson.Write(new VaranegarAuthenticationSettings { AccYear = 1405, CenterId = 1 });
        c.EncryptedAuthenticationSettings = secrets.Protect(ErpSettingsJson.Write(new ErpUsernamePassword { Username = "user", Password = "password" }));
        var logins = 0;
        using var handler = new ErpTestHttpHandler(request =>
        {
            if (request.Method == HttpMethod.Post)
            {
                logins++;
                return Reply("{\"Token\":\"test-token\",\"expiresAt\":\"2099-01-01T00:00:00Z\"}");
            }
            return Reply("{\"value\":[]}");
        });
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var provider = Provider(handler, secrets, memory);
        await provider.GetProductsAsync(c, 0, 10, CancellationToken.None);
        c.ConfigurationVersion = Guid.NewGuid();
        await provider.GetProductsAsync(c, 0, 10, CancellationToken.None);
        Assert.That(logins, Is.EqualTo(2));
    }

    [Test]
    public void Unlisted_destination_is_blocked_before_login_or_read()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("{\"value\":[]}"));
        var c = Connection();
        c.BaseUrl = "https://not-approved.example.test/";
        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await Provider(handler).GetProductsAsync(c, 0, 10, CancellationToken.None));
        Assert.That(error.Code, Is.EqualTo("erp_destination_not_allowed"));
        Assert.That(handler.Requests, Is.Empty);
    }

    [Test]
    public void Unsupported_schedule_and_cross_company_route_are_rejected()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("{\"value\":[]}"));
        var provider = Provider(handler);
        var router = new ErpOperationRouter(null, new ErpProviderResolver(new IErpProvider[] { provider }));
        var c = Connection();
        c.CompanyCode = "company-a";
        c.Provider = "Varanegar";
        var route = new ErpOperationConfiguration { CompanyCode = "company-b", Operation = "Products" };
        Assert.That(Assert.Throws<ErpIntegrationException>(() => router.Validate(route, c)).Code, Is.EqualTo("connection_company_mismatch"));
        route.CompanyCode = c.CompanyCode;
        route.Operation = "Prices";
        route.ScheduleEnabled = true;
        Assert.That(Assert.Throws<ErpIntegrationException>(() => router.Validate(route, c)).Code, Is.EqualTo("operation_schedule_not_supported"));
    }

    [Test]
    public async Task Odata_server_paging_is_followed_within_requested_batch()
    {
        var calls = 0;
        using var handler = new ErpTestHttpHandler(_ =>
        {
            calls++;
            return calls == 1
                ? Reply("{\"value\":[{\"Id\":1,\"GoodsCode\":\"a\",\"GoodsName\":\"A\",\"NoSaleFlag\":0,\"NoStockFlag\":0}],\"@odata.nextLink\":\"?page=2\"}")
                : Reply("{\"value\":[{\"Id\":2,\"GoodsCode\":\"b\",\"GoodsName\":\"B\",\"NoSaleFlag\":0,\"NoStockFlag\":0}]}");
        });
        var result = await Provider(handler).GetProductsAsync(Connection(), 0, 2, CancellationToken.None);
        Assert.That(result.Items, Has.Count.EqualTo(2));
        Assert.That(calls, Is.EqualTo(2));
    }

    private static VaranegarProvider Provider(ErpTestHttpHandler handler, ErpSecrets secrets = null, IMemoryCache memory = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        { ["BonakMarket:ERP:AllowedAuthorities:0"] = "erp.example.test" }).Build();
        var endpoints = new ErpEndpointPolicy(config);
        var transport = new ErpHttpTransport(new ErpTestHttpFactory(handler), endpoints);
        var auth = new ErpAuthenticationResolver(new IErpAuthenticator[]
        {
            new NoAuthentication(), new VaranegarAuthenticator(transport, endpoints,
                secrets ?? new ErpSecrets(new EphemeralDataProtectionProvider()), new ErpTokenCache(memory ?? new MemoryCache(new MemoryCacheOptions())))
        });
        return new VaranegarProvider(new VaranegarODataClient(new ErpHttpClient(transport, endpoints, auth), endpoints), endpoints);
    }
    private static HttpResponseMessage Reply(string json) => new(HttpStatusCode.OK)
        { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}
