using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using BonakMarket.Engine.Modularity;
using Moq;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Any;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.AspNetCore.Routing;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.PaymentGateway.Controllers;
using NUnit.Framework;
using BonakMarket.Identity.Controllers;
using BonakMarket.Identity.Models;
using BonakMarket.Identity.Swagger;
using BonakMarket.Identity.Serialization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.Options;
using BonakMarket.Json;
using BonakMarket.StorefrontApi.Controllers;
using BonakMarket.StorefrontApi.Swagger;
using Swashbuckle.AspNetCore.Swagger;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public class SwaggerContractTests
{
    [TestCase("identity", "identity", "api/identity/v1/auth/sms/request", true)]
    [TestCase("identity", "identity", "api/sms-login/session", false)]
    [TestCase("identity", "storefront", "api/storefront/v1/cart", false)]
    [TestCase("identity", null, "api/sms-gateway/test", false)]
    [TestCase("storefront", "storefront", "api/storefront/v1/cart", true)]
    [TestCase("storefront", "identity", "api/identity/v1/me/profile", false)]
    [TestCase("catalog1", "catalog1", "odata/v1/Products", true)]
    [TestCase("catalog1", "identity", "api/identity/v1/auth/session", false)]
    [TestCase("catalog1", "identity", "api/sms-login/session", false)]
    [TestCase("catalog1", "storefront", "api/storefront/v1/cart", false)]
    public void Document_inclusion_is_independent_of_registration_order(string document, string group, string path, bool expected)
    {
        var api = new ApiDescription { GroupName = group, RelativePath = path };
        bool Original(string name, ApiDescription description) =>
            description.GroupName == null || description.GroupName == name;
        Assert.That(IdentitySwaggerConfiguration.Includes(document, api,
            (name, description) => StorefrontSwaggerConfiguration.Includes(name, description, Original)), Is.EqualTo(expected));
        Assert.That(StorefrontSwaggerConfiguration.Includes(document, api,
            (name, description) => IdentitySwaggerConfiguration.Includes(name, description, Original)), Is.EqualTo(expected));
    }

    [TestCase("/docs/identity/identity/swagger.json", true, false)]
    [TestCase("/docs/storefront/storefront/swagger.json", false, true)]
    [TestCase("/docs/identity/storefront/swagger.json", false, false)]
    [TestCase("/docs/storefront/identity/swagger.json", false, false)]
    [TestCase("/docs/identity/catalog1/swagger.json", false, false)]
    [TestCase("/docs/api/identity/swagger.json", false, false)]
    [TestCase("/docs/customer/identity/swagger.json", false, false)]
    [TestCase("/docs/identity/identity/swagger.yaml", false, false)]
    public void Only_the_owning_module_serves_its_document(string path, bool identity, bool storefront)
    {
        Assert.That(IdentitySwaggerConfiguration.IsDocumentPath(new PathString(path), "/docs/identity", "identity"), Is.EqualTo(identity));
        Assert.That(StorefrontSwaggerConfiguration.IsDocumentPath(new PathString(path)), Is.EqualTo(storefront));
    }

    [TestCase(true, "Development", false, true)]
    [TestCase(true, "Production", true, true)]
    [TestCase(true, "Production", false, false)]
    [TestCase(false, "Development", true, false)]
    [TestCase(false, "Production", true, false)]
    public void Customer_portal_discovers_storefront_from_module_catalog_without_shared_swagger_options(
        bool installed, string environmentName, bool optIn, bool expected)
    {
        var catalog = new Mock<IModuleCatalog>();
        catalog.Setup(x => x.HasModule("BonakMarket.StorefrontApi")).Returns(installed);
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(x => x.EnvironmentName).Returns(environmentName);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string> { ["StorefrontApi:EnableSwagger"] = optIn.ToString() }).Build();

        Assert.That(IdentitySwaggerConfiguration.IsStorefrontDocumentationEnabled(
            catalog.Object, configuration, environment.Object), Is.EqualTo(expected));
    }

    [Test]
    public void Unified_login_returns_token_pair_and_profile_state()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(new MobileSmsSignInResponse(
            "access", "refresh", "Bearer", 600, true, new[] { "guildId" }), options));
        Assert.That(json.RootElement.GetProperty("accessToken").GetString(), Is.EqualTo("access"));
        Assert.That(json.RootElement.GetProperty("refreshToken").GetString(), Is.EqualTo("refresh"));
        Assert.That(json.RootElement.GetProperty("expiresIn").GetInt32(), Is.EqualTo(600));
        Assert.That(json.RootElement.GetProperty("profileRequired").GetBoolean(), Is.True);
        Assert.That(json.RootElement.TryGetProperty("profilePath", out _), Is.False);
    }

    [Test]
    public void Storefront_result_filter_serializes_camel_case_and_utc_without_changing_file_or_error_results()
    {
        var filter = typeof(StorefrontController).GetCustomAttributes(true)
            .OfType<IAlwaysRunResultFilter>().Single();
        var action = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor());
        var result = new OkObjectResult(new PageDto<DateTime>(new[]
        {
            new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Unspecified)
        }, 1, 20, 1, 1));
        var context = new ResultExecutingContext(action, new List<IFilterMetadata>(), result, new object());
        filter.OnResultExecuting(context);

        var formatter = result.Formatters.OfType<SystemTextJsonOutputFormatter>().Single();
        Assert.That(result.ContentTypes, Is.EqualTo(new[] { "application/json" }));
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result.Value, formatter.SerializerOptions));
        Assert.That(json.RootElement.GetProperty("items")[0].GetString(), Is.EqualTo("2026-12-08T10:00:00Z"));
        Assert.That(json.RootElement.GetProperty("page").GetInt32(), Is.EqualTo(1));
        Assert.That(json.RootElement.GetProperty("hasNextPage").GetBoolean(), Is.False);

        var error = new BadRequestObjectResult(new ProblemDetails { Status = 400 });
        filter.OnResultExecuting(new ResultExecutingContext(action, new List<IFilterMetadata>(), error, new object()));
        Assert.That(error.Formatters, Is.Empty);

        var file = new FileContentResult(Array.Empty<byte>(), "application/octet-stream");
        var fileContext = new ResultExecutingContext(action, new List<IFilterMetadata>(), file, new object());
        filter.OnResultExecuting(fileContext);
        Assert.That(fileContext.Result, Is.SameAs(file));
    }

    [Test]
    public void Identity_result_filter_changes_only_canonical_success_dto_names()
    {
        using var provider = CreateSwaggerProvider(useHostJson: true);
        var mvc = provider.GetRequiredService<IOptions<MvcOptions>>().Value;
        var filter = (IResultFilter)mvc.Filters.OfType<ServiceFilterAttribute>()
            .Single(x => x.ServiceType.Name == "IdentityJsonResponseFilter").CreateInstance(provider);
        var host = provider.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions;
        Assert.That(host.PropertyNamingPolicy, Is.Null);
        Assert.That(host.PropertyNameCaseInsensitive, Is.False);

        var http = new DefaultHttpContext();
        http.Request.Path = "/api/identity/v1/me/profile";
        var descriptor = new ControllerActionDescriptor { ControllerTypeInfo = typeof(ProfileApiController).GetTypeInfo() };
        var action = new ActionContext(http, new RouteData(), descriptor);
        var dto = new CustomerProfileDto(1, "user", "First", null, null, null, false, null,
            new GuildDto(7, "guild", "Guild", true), Array.Empty<string>());
        var result = new OkObjectResult(dto);
        filter.OnResultExecuting(new ResultExecutingContext(action, new List<IFilterMetadata>(), result, new object()));
        var formatter = result.Formatters.OfType<SystemTextJsonOutputFormatter>().Single();
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result.Value, formatter.SerializerOptions));
        Assert.That(json.RootElement.GetProperty("firstName").GetString(), Is.EqualTo("First"));
        Assert.That(json.RootElement.TryGetProperty("FirstName", out _), Is.False);
        Assert.That(json.RootElement.GetProperty("guild").GetProperty("isActive").GetBoolean(), Is.True);
        Assert.That(json.RootElement.TryGetProperty("lastName", out _), Is.False);
        Assert.That(json.RootElement.TryGetProperty("profileRequired", out _), Is.True);

        var error = new BadRequestObjectResult(new ProblemDetails { Status = 400 });
        filter.OnResultExecuting(new ResultExecutingContext(action, new List<IFilterMetadata>(), error, new object()));
        Assert.That(error.Formatters, Is.Empty);

        var empty = new NoContentResult();
        var emptyContext = new ResultExecutingContext(action, new List<IFilterMetadata>(), empty, new object());
        filter.OnResultExecuting(emptyContext);
        Assert.That(emptyContext.Result, Is.SameAs(empty));

        http.Request.Path = "/sms-login/account/profile";
        var legacy = new OkObjectResult(dto);
        filter.OnResultExecuting(new ResultExecutingContext(action, new List<IFilterMetadata>(), legacy, new object()));
        Assert.That(legacy.Formatters, Is.Empty);
    }

    private static ServiceProvider CreateSwaggerProvider(bool useHostJson = false)
    {
        var services = new ServiceCollection();
        services.AddSingleton(Mock.Of<IWebHostEnvironment>());
        services.AddLogging();
        services.AddAntiforgery(o => o.HeaderName = "X-Test-CSRF");
        services.AddMvcCore().AddApiExplorer().ConfigureApplicationPartManager(parts =>
        {
            parts.ApplicationParts.Clear();
            parts.ApplicationParts.Add(new AssemblyPart(typeof(SmsLoginApiController).Assembly));
            parts.ApplicationParts.Add(new AssemblyPart(typeof(StorefrontController).Assembly));
            parts.ApplicationParts.Add(new AssemblyPart(typeof(StorefrontPaymentsController).Assembly));
        });
        if (useHostJson)
            services.Configure<JsonOptions>(o => o.JsonSerializerOptions.ApplyFrom(SmartJsonOptions.Default));

        // Simulate inherited OData Basic security registration, which must not leak.
        services.AddSwaggerGen(o =>
        {
            o.SwaggerDoc("catalog1", new OpenApiInfo { Title = "Integration", Version = "v1" });
            o.AddSecurityDefinition("Basic", new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "basic" });
            o.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Basic" } }] = Array.Empty<string>()
            });
        });
        services.AddIdentityJson();
        services.AddIdentitySwagger();
        services.AddStorefrontSwagger();

        return services.BuildServiceProvider();
    }

    [Test]
    public void Request_and_response_schemas_match_validation_and_serialization()
    {
        using var provider = CreateSwaggerProvider(useHostJson: true);
        var swagger = provider.GetRequiredService<ISwaggerProvider>();
        var storefront = swagger.GetSwagger("storefront");
        var schemas = storefront.Components.Schemas;

        void Required(string model, params string[] fields)
        {
            foreach (string field in fields)
            {
                Assert.That(schemas[model].Required, Does.Contain(field), model);
                Assert.That(schemas[model].Properties[field].Nullable, Is.False, $"{model}.{field}");
            }
        }

        Required("AddCartItem", "productId");
        Required("VariantChoice", "variantAttributeId", "valueId");
        Required("CheckoutAddressesRequest", "revision");
        Required("CheckoutPaymentSelectionRequest", "revision");
        Required("CheckoutShippingSelectionRequest", "revision", "observedRate");
        Required("CheckoutDeliverySlotRequest", "revision", "deliverySlotId");
        Required("CheckoutAttributesRequest", "revision", "configurationRevision", "choices");
        Required("CheckoutAttributeChoice", "attributeId", "valueId");
        Required("PrepareCheckoutReviewRequest", "revision");
        Required("ConfirmCheckoutRequest", "revision", "expectedOrderTotal", "acceptTerms");
        Required("FeedbackCreateRequest", "type");
        Required("FeedbackReplyRequest", "revision");
        Required("FeedbackStateRequest", "revision");
        Required("ReturnQuantity", "orderItemId", "quantity");
        Required("SavedListQuantityRequest", "quantity");
        Required("NotificationPreferenceRequest", "enabled");
        Required("SavedListNotificationPreferencesRequest", "priceDrop", "discount", "backInStock");
        Required("StockSubscriptionChannelRequest", "channel");

        foreach (string name in new[] { "AddCartItem", "ProductQuoteRequest" })
        {
            Assert.That(schemas[name].Required, Does.Not.Contain("quantity"));
            Assert.That(((OpenApiInteger)schemas[name].Properties["quantity"].Default).Value, Is.EqualTo(1));
        }

        Assert.That(schemas["UpdateCartItem"].AnyOf.SelectMany(x => x.Required), Is.EquivalentTo(new[] { "quantity", "active" }));
        Assert.That(schemas["ConfirmCheckoutRequest"].Properties["expectedOrderTotal"].Minimum, Is.Zero);
        Assert.That(schemas["OrderDetailDto"].Required, Does.Contain("order").And.Contain("allowedActions"));
        Assert.That(schemas["OrderStatusDto"].Properties["code"].Enum.Cast<OpenApiString>()
            .Select(x => x.Value), Does.Contain("partially_refunded").And.Contain("not_yet_shipped").And.Contain("unknown"));

        var reviews = storefront.Paths["/api/storefront/v1/products/{productId}/reviews"].Operations[OperationType.Post];
        foreach (var form in reviews.RequestBody.Content.Values)
            Assert.That(form.Schema.Required, Does.Contain("rating"));

        Assert.That(schemas["ConfirmCheckoutRequest"].Properties["acceptTerms"].Enum.Cast<OpenApiBoolean>()
            .Select(x => x.Value), Is.EqualTo(new[] { true }));
        Assert.That(schemas["CustomerNotificationDto"].Properties["type"].Enum.Cast<OpenApiString>()
            .Select(x => x.Value), Is.EquivalentTo(new[] { "order_placed", "payment_confirmed", "order_shipped",
                "order_delivered", "order_cancelled", "back_in_stock", "shopping_list_back_in_stock",
                "shopping_list_price_drop", "shopping_list_discount", "unknown" }));
        foreach (var name in new[] { "productId", "shoppingListId", "shoppingListItemId" })
        {
            var notification = schemas["CustomerNotificationDto"];
            Assert.That(notification.Properties[name].Type, Is.EqualTo("integer"));
            Assert.That(notification.Properties[name].Nullable, Is.False);
            Assert.That(notification.Required, Does.Not.Contain(name));
        }
        Assert.That(schemas["FeedbackSummaryDto"].Properties["status"].Enum.Cast<OpenApiInteger>()
            .Select(x => x.Value), Is.EquivalentTo(new[] { 1, 2, 3 }));
        Assert.That(schemas["StockSubscriptionChannelRequest"].Properties["channel"].Enum.Cast<OpenApiString>()
            .Select(x => x.Value), Is.EquivalentTo(new[] { "email", "sms", "in_app" }));

        foreach (var (model, property, target) in new[]
        {
            ("ProductDto", "price", "PriceDto"),
            ("OrderDetailDto", "shippingAddress", "OrderAddressDto"),
            ("CheckoutSessionDto", "shippingMethod", "CheckoutShippingOptionDto"),
            ("SavedListCopyResultDto", "cart", "CartStateDto")
        })
        {
            var alternatives = schemas[model].Properties[property].OneOf;
            Assert.That(alternatives.Any(x => x.Reference?.Id == target), Is.True, property);
            Assert.That(alternatives.Any(x => x.Nullable && x.Enum.Single() is OpenApiNull), Is.True, property);
            Assert.That(schemas[target].Nullable, Is.False, target);
        }

        var identity = swagger.GetSwagger("identity");
        var address = identity.Components.Schemas["AddressUpdateRequest"];
        Assert.That(identity.Components.Schemas["MobileSmsSignInResponse"].Required, Does.Contain("accessToken"));
        Assert.That(identity.Components.Schemas["IdentityTokenResponse"].Required, Does.Contain("accessToken"));
        Assert.That(address.Required, Is.EquivalentTo(new[] { "firstName", "lastName", "stateProvinceId" }));
        Assert.That(address.Required.All(name => !address.Properties[name].Nullable), Is.True);
        Assert.That(address.Properties["firstName"].MinLength, Is.EqualTo(1));
        Assert.That(address.Properties["lastName"].MinLength, Is.EqualTo(1));
        Assert.That(address.Properties["stateProvinceId"].Minimum, Is.EqualTo(1));
        Assert.That(address.Properties["cityId"].Nullable, Is.True);
        var guildAlternatives = identity.Components.Schemas["CustomerProfileDto"].Properties["guild"].OneOf;
        Assert.That(guildAlternatives.Any(x => x.Reference?.Id == "GuildDto"), Is.True);
        Assert.That(guildAlternatives.Any(x => x.Nullable && x.Enum.Single() is OpenApiNull), Is.True);
        Assert.That(identity.Paths["/api/identity/v1/auth/logout"].Operations[OperationType.Post].RequestBody.Required, Is.False);
        foreach (var schema in identity.Components.Schemas.Values)
        {
            Assert.That(schema.Properties.Keys.All(name => name == JsonNamingPolicy.CamelCase.ConvertName(name)), Is.True);
            Assert.That(schema.Required, Is.SubsetOf(schema.Properties.Keys));
        }
    }

    [Test]
    public void Every_customer_error_documents_codes_for_its_operation_and_status()
    {
        using var provider = CreateSwaggerProvider();
        var swagger = provider.GetRequiredService<ISwaggerProvider>();
        var identity = swagger.GetSwagger("identity");
        var storefront = swagger.GetSwagger("storefront");

        var catalog = (OpenApiObject)identity.Extensions["x-error-catalog"];
        var storefrontCatalog = (OpenApiObject)storefront.Extensions["x-error-catalog"];
        Assert.That(storefrontCatalog.Keys, Is.EquivalentTo(catalog.Keys));
        Assert.That(swagger.GetSwagger("catalog1").Extensions.ContainsKey("x-error-catalog"), Is.False);
        foreach (var (code, entry) in catalog)
        {
            var messages = (OpenApiObject)entry;
            string english = ((OpenApiString)messages["en"]).Value;
            string persian = ((OpenApiString)messages["fa"]).Value;
            Assert.That(english, Is.Not.Null.And.Not.Empty, code);
            Assert.That(persian, Is.Not.Null.And.Not.Empty.And.Not.EqualTo(english), code);
            var storefrontMessages = (OpenApiObject)storefrontCatalog[code];
            Assert.That(((OpenApiString)storefrontMessages["fa"]).Value, Is.EqualTo(persian), code);
            Assert.That(((OpenApiString)storefrontMessages["en"]).Value, Is.EqualTo(english), code);
        }

        static string[] Codes(OpenApiResponse response) =>
            ((OpenApiArray)response.Extensions["x-error-codes"]).Cast<OpenApiString>().Select(x => x.Value).ToArray();

        foreach (var document in new[] { identity, storefront })
        foreach (var path in document.Paths)
        foreach (var operation in path.Value.Operations.Values)
        {
            Assert.That(Codes(operation.Responses["500"]), Does.Contain("internal_error"), path.Key);
            foreach (var (key, response) in operation.Responses)
            {
                if (!int.TryParse(key, out int status) || status < 400)
                {
                    Assert.That(response.Extensions.ContainsKey("x-error-codes"), Is.False);
                    continue;
                }

                var codes = Codes(response);
                Assert.That(codes, Is.Not.Empty.And.Unique, path.Key);
                Assert.That(codes, Is.SubsetOf(catalog.Keys), path.Key);
                Assert.That(codes.All(x => response.Description.Contains(x)), Is.True, path.Key);
                var problem = response.Content["application/problem+json"];
                if (problem.Example is OpenApiObject example)
                {
                    string exampleCode = ((OpenApiString)example["code"]).Value;
                    Assert.That(codes, Does.Contain(exampleCode), path.Key);
                    var messages = (OpenApiObject)catalog[exampleCode];
                    Assert.That(((OpenApiString)example["message"]).Value, Is.EqualTo(((OpenApiString)messages["en"]).Value), path.Key);
                }
            }
        }

        void Check(string path, OperationType verb, string status, params string[] expected)
        {
            var document = path.StartsWith("/api/identity/") ? identity : storefront;
            var response = document.Paths[path].Operations[verb].Responses[status];
            Assert.That(Codes(response), Is.SupersetOf(expected), path);
        }

        const string api = "/api/storefront/v1";
        Check(api + "/cart/free-shipping", OperationType.Get, "429", "guest_cart_rate_limited");
        Check(api + "/cart/free-shipping", OperationType.Get, "409", "cart_busy");
        Check(api + "/cart/items", OperationType.Post, "404", "product_not_found");
        Check(api + "/pages/{id}", OperationType.Get, "404", "page_not_found");
        Check(api + "/checkout/sessions/{id}/confirm", OperationType.Post, "409", "order_total_or_cart_changed", "idempotency_conflict");
        Check(api + "/checkout/sessions/{id}/attributes", OperationType.Put, "422", "checkout_attributes_invalid");
        Check(api + "/orders/{orderId}/payments", OperationType.Post, "503", "payment_start_requires_reconciliation");
        Check(api + "/orders/{id}/cancel", OperationType.Post, "409", "order_cancellation_not_allowed");
        Check(api + "/me/feedbacks/{id}/messages", OperationType.Post, "409", "feedback_closed", "feedback_conflict");
        Check("/api/identity/v1/auth/sms/request", OperationType.Post, "429", "otp_resend_too_soon", "otp_daily_limit");
        Check("/api/identity/v1/auth/sms/verify", OperationType.Post, "400", "invalid_code", "otp_expired");
        Check("/api/identity/v1/auth/refresh", OperationType.Post, "401", "invalid_refresh_token");
        Check("/api/identity/v1/me/addresses/settings", OperationType.Get, "409", "iran_not_configured");
    }

    [Test]
    public void Generated_documents_separate_customer_routes_security_and_schemas()
    {
        using var provider = CreateSwaggerProvider();
        var swagger = provider.GetRequiredService<ISwaggerProvider>();
        var identity = swagger.GetSwagger("identity");
        var storefront = swagger.GetSwagger("storefront");
        var integration = swagger.GetSwagger("catalog1");

        Assert.That(identity.Paths.Keys, Is.Not.Empty);
        Assert.That(identity.Paths.Keys.All(x => x.StartsWith("/api/identity/v1/")), Is.True);
        Assert.That(storefront.Paths.Keys, Is.Not.Empty);
        Assert.That(storefront.Paths.Keys.All(x => x.StartsWith("/api/storefront/v1/")), Is.True);
        foreach (var path in new[] { "/wishlist", "/reward-points", "/stock-subscriptions", "/orders/{orderId}/shipments",
            "/shipments/{id}", "/recurring-payments", "/returns", "/orders/{id}/returns", "/downloads",
            "/checkout/readiness", "/checkout/start", "/checkout/shipping-options", "/checkout/payment-methods",
            "/checkout/sessions", "/checkout/sessions/current", "/checkout/sessions/{id}",
            "/checkout/sessions/{id}/addresses", "/checkout/sessions/{id}/shipping-options",
            "/checkout/sessions/{id}/shipping-method", "/checkout/sessions/{id}/payment-methods",
            "/checkout/sessions/{id}/payment-method", "/checkout/sessions/{id}/review",
            "/checkout/sessions/{id}/confirm", "/checkout/sessions/{id}/confirmation",
            "/products/{productId}/reviews", "/orders/{id}/browser-actions", "/orders/{id}/payment-status", "/cart/gift-cards",
            "/products/{productId}/share", "/wishlist/share", "/saved-lists", "/saved-lists/{listId}",
            "/saved-lists/{listId}/notifications", "/saved-lists/{listId}/items", "/saved-lists/{listId}/items/{itemId}",
            "/saved-lists/{listId}/items/{itemId}/cart", "/saved-lists/{listId}/cart" })
        {
            var key = "/api/storefront/v1" + path;
            Assert.That(storefront.Paths.ContainsKey(key), Is.True, key);
            foreach (var operation in storefront.Paths[key].Operations.Values)
                Assert.That(operation.Security.Count, Is.EqualTo(1), key);
        }
        Assert.That(storefront.Paths["/api/storefront/v1/saved-lists"].Operations[OperationType.Post].Responses.ContainsKey("201"), Is.True);
        Assert.That(storefront.Paths["/api/storefront/v1/saved-lists/{listId}"].Operations[OperationType.Delete].Responses.ContainsKey("204"), Is.True);
        var actualOperations = storefront.Paths.SelectMany(path => path.Value.Operations.Keys
            .Select(verb => verb.ToString().ToUpperInvariant() + " " +
                path.Key.Substring("/api/storefront/v1/".Length).ToLowerInvariant())).ToArray();
        Assert.That(actualOperations, Is.EquivalentTo(StorefrontOperationDocumentation.DocumentedOperations));
        foreach (var path in storefront.Paths)
        foreach (var operation in path.Value.Operations.Values)
        {
            Assert.That(operation.Summary, Is.Not.Null.And.Not.Empty, path.Key);
            Assert.That(operation.Description, Is.Not.Null.And.Not.Empty, path.Key);
            foreach (var response in operation.Responses)
            {
                if (int.TryParse(response.Key, out var status) && status >= 400 && status < 600)
                {
                    var problem = response.Value.Content["application/problem+json"];
                    Assert.That(problem.Schema.Reference.Id, Is.EqualTo("StorefrontProblemDetails"), path.Key);
                    Assert.That(problem.Example, Is.Not.Null, path.Key);
                }
                if (response.Key is "204" or "202" or "302")
                    Assert.That(response.Value.Content, Is.Empty, path.Key);
            }
            if (operation.RequestBody != null)
                Assert.That(operation.RequestBody.Content.Values.All(x => x.Example != null), Is.True, path.Key);
        }
        Assert.That(storefront.Components.Schemas["StorefrontProblemDetails"].Required,
            Is.SupersetOf(new[] { "status", "code", "title", "traceId" }));
        var storefrontProblem = storefront.Components.Schemas["StorefrontProblemDetails"];
        Assert.That(storefrontProblem.Properties.ContainsKey("errors"), Is.False);
        Assert.That(storefrontProblem.Properties.Keys, Is.EquivalentTo(new[]
        {
            "status", "code", "title", "message", "traceId", "type", "detail", "retryAfter",
            "warnings", "blockers", "sessionId", "conflicts", "fieldErrors"
        }));
        foreach (var operation in identity.Paths.Values.SelectMany(x => x.Operations.Values))
        foreach (var response in operation.Responses.Values)
        {
            if (response.Content.TryGetValue("application/problem+json", out var problem))
            {
                Assert.That(problem.Schema.Properties.Keys, Is.EquivalentTo(storefrontProblem.Properties.Keys));
                Assert.That(problem.Schema.Required, Is.EquivalentTo(storefrontProblem.Required));
                foreach (var (name, property) in storefrontProblem.Properties)
                    Assert.That(problem.Schema.Properties[name].Type, Is.EqualTo(property.Type), name);
            }
        }
        Assert.That(identity.Components.Schemas.ContainsKey("StorefrontProblemDetails"), Is.False);
        Assert.That(integration.Components.Schemas.ContainsKey("StorefrontProblemDetails"), Is.False);
        foreach (var route in new[] { "/downloads/{id}/file", "/downloads/{id}/license" })
        {
            var operation = storefront.Paths["/api/storefront/v1" + route].Operations.Values.Single();
            Assert.That(operation.Responses["200"].Content["application/octet-stream"].Schema.Format, Is.EqualTo("binary"));
            Assert.That(operation.Responses["302"].Headers.ContainsKey("Location"), Is.True);
        }
        Assert.That(integration.Paths.Keys, Is.Empty);
        Assert.That(integration.Components.SecuritySchemes.Keys, Does.Contain("Basic"));

        foreach (var doc in new[] { identity, storefront })
        {
            Assert.That(doc.Components.SecuritySchemes.Keys, Is.EquivalentTo(doc == identity ? new[] { "Bearer" } : new[] { "Bearer", "GuestCartToken" }));
            Assert.That(doc.SecurityRequirements, Is.Empty);
            var ids = doc.Paths.Values.SelectMany(p => p.Operations.Values).Select(o => o.OperationId).ToArray();
            Assert.That(ids.All(id => !string.IsNullOrWhiteSpace(id)), Is.True);
            Assert.That(ids.Distinct().Count(), Is.EqualTo(ids.Length));
        }

        Assert.That(identity.Paths.ContainsKey("/api/identity/v1/auth/session"), Is.False);
        Assert.That(identity.Paths.Keys.Any(x => x.Contains("/auth/mobile/")), Is.False);
        var logout = identity.Paths["/api/identity/v1/auth/logout"].Operations[OperationType.Post];
        Assert.That(logout.Security.Count, Is.EqualTo(2));
        Assert.That(logout.Security.Any(x => x.Count == 0), Is.True);
        var request = identity.Paths["/api/identity/v1/auth/sms/request"].Operations[OperationType.Post];
        Assert.That(request.Security, Is.Empty);
        Assert.That(request.Parameters.Any(p => p.Name == "X-Test-CSRF"), Is.False);
        Assert.That(request.Responses["200"].Content, Is.Not.Empty);
        foreach (var path in new[] { "/api/identity/v1/auth/sms/request", "/api/identity/v1/auth/sms/verify" })
        {
            var mobile = identity.Paths[path].Operations[OperationType.Post];
            Assert.That(mobile.Security, Is.Empty);
            Assert.That(mobile.Parameters.Any(p => p.Name == "X-Test-CSRF"), Is.False);
            Assert.That(mobile.Responses["200"].Content, Is.Not.Empty);
            Assert.That(mobile.Responses.ContainsKey("503"), Is.True);
        }
        var refresh = identity.Paths["/api/identity/v1/auth/refresh"].Operations[OperationType.Post];
        Assert.That(refresh.Security, Is.Empty);
        Assert.That(refresh.Parameters.Any(p => p.Name == "X-Test-CSRF"), Is.False);
        var profile = identity.Paths["/api/identity/v1/me/profile"].Operations[OperationType.Put];
        Assert.That(profile.Security.Count, Is.EqualTo(1));
        Assert.That(profile.Parameters.Any(p => p.Name == "X-Test-CSRF"), Is.False);
        Assert.That(profile.Responses.ContainsKey("422"), Is.True);
        Assert.That(profile.Responses["422"].Content["application/problem+json"].Schema.Properties.ContainsKey("code"), Is.True);
        foreach (var path in new[] { "/bootstrap", "/pages", "/pages/{id}", "/products/facets", "/products/suggestions", "/categories", "/categories/{id}", "/brands", "/brands/{id}" })
            Assert.That(storefront.Paths["/api/storefront/v1" + path].Operations[OperationType.Get].Security.Any(s => s.Count == 0), Is.True);
        foreach (var path in new[] { "/me/summary", "/me/reviews", "/me/frequently-purchased" })
            Assert.That(storefront.Paths["/api/storefront/v1" + path].Operations[OperationType.Get].Security.Any(s => s.Count == 0), Is.False);
        foreach (var schemaName in new[] { "CategoryDto", "BrandDto" })
        {
            var schema = storefront.Components.Schemas[schemaName];
            Assert.That(schema.Properties.ContainsKey("mediaFileId"), Is.True);
            Assert.That(schema.Properties.ContainsKey("imageUrl"), Is.True);
            Assert.That(schema.Properties["imageUrl"].Type, Is.EqualTo("string"));
        }
        Assert.That(storefront.Components.Schemas["CategoryDto"].Properties.Keys, Does.Contain("hasChildren"));
        Assert.That(storefront.Components.Schemas["CategoryDto"].Properties.Keys, Does.Contain("showOnHomePage"));
        Assert.That(storefront.Components.Schemas["BrandDto"].Properties.Keys, Does.Contain("displayOrder"));
        foreach (var property in new[] { "availability", "minimumQuantity", "maximumQuantity", "quantityStep",
            "allowedQuantities", "quantityUnit", "requiresConfiguration", "canAddToCart", "hasDiscount", "isPreOrder" })
            Assert.That(storefront.Components.Schemas["ProductDto"].Properties.Keys, Does.Contain(property));
        foreach (var property in new[] { "pricingQuantity", "retailPrice", "savingPercentage", "savingAmount", "savingReference", "taxInclusive" })
            Assert.That(storefront.Components.Schemas["PriceDto"].Properties.Keys, Does.Contain(property));
        var frequent = storefront.Paths["/api/storefront/v1/me/frequently-purchased"].Operations[OperationType.Get];
        Assert.That(frequent.Parameters.Select(x => x.Name), Is.EquivalentTo(new[] { "page", "pageSize", "search", "categoryIds", "brandIds", "hasTierPrice", "minPrice", "maxPrice", "inStock", "hasDiscount", "showOnHomePage", "isFeatured", "specificationOptionIds", "includePrice" }).IgnoreCase);
        Assert.That(storefront.Components.Schemas["CatalogFacetsDto"].Properties.Keys, Does.Contain("priceRange"));
        Assert.That(storefront.Components.Schemas["CatalogFacetsDto"].Properties.Keys, Does.Contain("availability"));
        var products = storefront.Paths["/api/storefront/v1/products"].Operations[OperationType.Get];
        Assert.That(products.Security.Any(s => s.Count == 0), Is.True);
        foreach (var removed in new[] { "/search", "/search/instant", "/search/facets", "/products/{id}/variants", "/products/{id}/price" })
            Assert.That(storefront.Paths.ContainsKey("/api/storefront/v1" + removed), Is.False);
        var suggestions = storefront.Paths["/api/storefront/v1/products/suggestions"].Operations[OperationType.Get];
        var facets = storefront.Paths["/api/storefront/v1/products/facets"].Operations[OperationType.Get];
        foreach (var operation in new[] { products, suggestions, facets })
            Assert.That(operation.Tags.Select(x => x.Name), Is.EqualTo(new[] { "Products" }));
        Assert.That(suggestions.Parameters.Select(x => x.Name), Is.EquivalentTo(new[] { "search", "limit" }).IgnoreCase);
        Assert.That(facets.Parameters.Select(x => x.Name), Is.EquivalentTo(
            new[] { "search", "categoryIds", "brandIds", "hasTierPrice", "minPrice", "maxPrice", "inStock", "hasDiscount", "showOnHomePage", "isFeatured", "specificationOptionIds" }).IgnoreCase);
        foreach (var operation in new[] { products, facets, frequent })
        {
            var parameters = operation.Parameters.Select(x => x.Name).ToArray();
            Assert.That(parameters, Does.Contain("categoryIds").IgnoreCase);
            Assert.That(parameters, Does.Contain("brandIds").IgnoreCase);
            Assert.That(parameters, Does.Not.Contain("categoryId").IgnoreCase);
            Assert.That(parameters, Does.Not.Contain("brandId").IgnoreCase);
        }
        Assert.That(products.Responses.ContainsKey("422"), Is.True);
        Assert.That(storefront.Components.Schemas["InstantSearchDto"].Properties.Keys, Does.Contain("categories").And.Contain("brands"));
        Assert.That(facets.Responses.ContainsKey("404"), Is.False);
        Assert.That(suggestions.Responses.ContainsKey("404"), Is.False);
        var related = storefront.Paths["/api/storefront/v1/products/{id}/related"].Operations[OperationType.Get];
        Assert.That(related.Security.Any(x => x.Count == 0), Is.True);
        Assert.That(related.Responses.ContainsKey("404"), Is.True);
        Assert.That(related.Parameters.Select(x => x.Name), Is.EquivalentTo(new[] { "id", "limit" }).IgnoreCase);
        var crossSells = storefront.Paths["/api/storefront/v1/cart/cross-sells"].Operations[OperationType.Get];
        Assert.That(crossSells.Security.Any(x => x.Count == 0), Is.False);
        Assert.That(crossSells.Security.SelectMany(s => s.Keys).Select(k => k.Reference.Id),
            Is.EquivalentTo(new[] { "Bearer", "GuestCartToken" }));
        Assert.That(crossSells.Parameters.Select(x => x.Name), Does.Contain("limit").IgnoreCase);
        var progress = storefront.Paths["/api/storefront/v1/cart/free-shipping"].Operations[OperationType.Get];
        Assert.That(progress.Security.Any(x => x.Count == 0), Is.False);
        Assert.That(progress.Security.SelectMany(s => s.Keys).Select(k => k.Reference.Id),
            Is.EquivalentTo(new[] { "Bearer", "GuestCartToken" }));
        Assert.That(progress.RequestBody, Is.Null);
        Assert.That(progress.Responses.Keys, Does.Contain("200").And.Contain("403"));
        Assert.That(storefront.Components.Schemas["FreeShippingProgressDto"].Properties.Keys,
            Is.EquivalentTo(new[] { "thresholdEnabled", "shippingRequired", "currencyCode", "taxInclusive",
                "thresholdAmount", "subtotal", "remainingAmount", "thresholdExceeded", "countryApplicable", "isFreeShipping" }));
        var quote = storefront.Paths["/api/storefront/v1/products/{id}/quote"].Operations[OperationType.Post];
        Assert.That(quote.Security.Any(x => x.Count == 0), Is.True);
        Assert.That(quote.Responses["200"].Content, Is.Not.Empty);
        Assert.That(quote.Parameters.Any(x => x.Name == "X-Test-CSRF"), Is.False);
        var cart = storefront.Paths["/api/storefront/v1/cart"].Operations[OperationType.Get];
        Assert.That(cart.Security.Any(s => s.Count == 0), Is.False);
        Assert.That(cart.Security.Count, Is.EqualTo(2));
        Assert.That(cart.Security.SelectMany(s => s.Keys).Select(k => k.Reference.Id), Is.EquivalentTo(new[] { "Bearer", "GuestCartToken" }));
        var create = storefront.Paths["/api/storefront/v1/cart/guest"].Operations[OperationType.Post];
        Assert.That(create.Security, Is.Empty);
        Assert.That(create.Responses.ContainsKey("429"), Is.True);
        var merge = storefront.Paths["/api/storefront/v1/cart/merge"].Operations[OperationType.Post];
        Assert.That(merge.Security.Count, Is.EqualTo(1));
        Assert.That(merge.Security.Single().Keys.Select(k => k.Reference.Id), Is.EquivalentTo(new[] { "Bearer", "GuestCartToken" }));
        Assert.That(storefront.Components.Schemas["CartStateDto"].Properties.ContainsKey("cartType"), Is.True);
        Assert.That(cart.Responses["200"].Content, Is.Not.Empty);
        var coupon = storefront.Paths["/api/storefront/v1/cart/coupon"].Operations[OperationType.Post];
        Assert.That(coupon.Responses.ContainsKey("200"), Is.True);
        Assert.That(coupon.Responses.ContainsKey("204"), Is.False);
        var transfer = storefront.Paths["/api/storefront/v1/wishlist/items/{id}/cart"].Operations[OperationType.Post];
        Assert.That(transfer.Responses.ContainsKey("200"), Is.True);

        foreach (var operation in storefront.Paths.Values.SelectMany(x => x.Operations.Values))
        {
            Assert.That(operation.Parameters.Where(x => x.In == ParameterLocation.Query)
                .All(x => x.Name == JsonNamingPolicy.CamelCase.ConvertName(x.Name)), Is.True);
            if (operation.RequestBody != null)
                Assert.That(operation.RequestBody.Required, Is.True);
        }

        Assert.That(products.Responses["200"].Content.Keys, Is.EqualTo(new[] { "application/json" }));
        Assert.That(quote.RequestBody.Content.Keys, Is.EqualTo(new[] { "application/json" }));
        Assert.That(((OpenApiInteger)products.Parameters.Single(x => x.Name == "page").Schema.Default).Value, Is.EqualTo(1));
        Assert.That(((OpenApiInteger)products.Parameters.Single(x => x.Name == "pageSize").Schema.Default).Value, Is.EqualTo(20));
        Assert.That(products.Parameters.Single(x => x.Name == "sort").Schema.Type, Is.EqualTo("string"));
        var page = storefront.Components.Schemas["ProductDtoPageDto"];
        Assert.That(page.Required, Is.SupersetOf(new[] { "items", "page", "pageSize", "totalCount", "totalPages", "hasNextPage", "hasPreviousPage" }));
        Assert.That(storefront.Components.Schemas["ProductDto"].Required, Does.Contain("name").And.Contain("allowedQuantities"));
        var attributes = storefront.Paths["/api/storefront/v1/checkout/sessions/{id}/attributes"].Operations;
        foreach (var verb in new[] { OperationType.Get, OperationType.Put })
        {
            var operation = attributes[verb];
            Assert.That(operation.Security.Any(s => s.Count == 0), Is.False);
            Assert.That(operation.Security.SelectMany(s => s.Keys).Select(k => k.Reference.Id), Is.EquivalentTo(new[] { "Bearer" }));
            Assert.That(operation.Responses.Keys, Does.Contain("200").And.Contain("409"));
        }
        Assert.That(attributes[OperationType.Get].RequestBody, Is.Null);
        Assert.That(storefront.Components.Schemas["CheckoutAttributesDto"].Properties.Keys,
            Is.EquivalentTo(new[] { "revision", "configurationRevision", "isComplete", "attributes" }));
        Assert.That(storefront.Components.Schemas["CheckoutSessionDto"].Properties["status"].Enum, Is.Not.Empty);
        foreach (var name in new[] { "CheckoutSessionDto", "CheckoutConfirmationDto", "StorefrontPaymentDto" })
            Assert.That(storefront.Components.Schemas[name].Properties["nextAction"].Enum, Is.Not.Empty, name);
        Assert.That(storefront.Components.Schemas["CheckoutSessionDto"].Properties.Keys,
            Does.Contain("confirmationSessionId").And.Contain("canPrepareReview").And.Contain("canReadReview"));
        Assert.That(storefront.Components.Schemas["OrderDto"].Properties.Keys,
            Does.Contain("scheduledDeliveryStartUtc").And.Contain("scheduledDeliveryEndUtc").And.Contain("scheduledDeliveryTimeZoneId"));
        Assert.That(storefront.Components.Schemas["ReturnCreatedDto"].Properties.Keys,
            Does.Contain("returnIds").And.Contain("items").And.Contain("warnings"));
        foreach (var route in new[] { "/checkout/readiness", "/checkout/shipping-options", "/checkout/payment-methods" })
            Assert.That(storefront.Paths["/api/storefront/v1" + route].Operations[OperationType.Get].Deprecated, Is.True);
        Assert.That(storefront.Paths["/api/storefront/v1/checkout/start"].Operations[OperationType.Post].Deprecated, Is.True);
        Assert.That(storefront.Paths["/api/storefront/v1/checkout/sessions/{id}"].Operations[OperationType.Delete]
            .Parameters.Single(x => x.Name == "revision").Required, Is.True);
        foreach (var route in new[] { "/categories", "/brands", "/orders", "/returns", "/products/{productId}/reviews",
            "/me/reviews", "/downloads", "/stock-subscriptions", "/recurring-payments", "/reward-points", "/pages", "/orders/{orderId}/payments" })
        {
            var operation = storefront.Paths["/api/storefront/v1" + route].Operations[OperationType.Get];
            Assert.That(operation.Parameters.Single(x => x.Name == "sort").Schema.Type, Is.EqualTo("string"), route);
            Assert.That(operation.Parameters.Single(x => x.Name == "sort").Schema.Enum, Is.Not.Empty, route);
        }
        var orderList = storefront.Paths["/api/storefront/v1/orders"].Operations[OperationType.Get];
        Assert.That(orderList.Parameters.Select(x => x.Name), Does.Contain("currencyCode").And.Contain("minTotal").And.Contain("maxTotal"));
        var paymentList = storefront.Paths["/api/storefront/v1/orders/{orderId}/payments"].Operations[OperationType.Get];
        Assert.That(paymentList.Parameters.Select(x => x.Name), Does.Contain("status").And.Contain("provider").And.Contain("fromDateUtc").And.Contain("toDateUtc"));
        Assert.That(storefront.Components.Schemas["CatalogFacetsDto"].Properties.Keys, Does.Contain("specifications").And.Contain("specificationsTruncated"));
        Assert.That(storefront.Components.Schemas["ProductDto"].Properties.Keys, Does.Contain("productId").And.Contain("reviewCount").And.Contain("averageRating"));
        Assert.That(storefront.Components.Schemas["CartLineDto"].Properties.Keys, Does.Contain("mediaFileId").And.Contain("thumbnailUrl"));
        Assert.That(storefront.Components.Schemas["PriceDto"].Properties.Keys,
            Does.Contain("unitPrice").And.Contain("regularUnitPrice").And.Contain("unitDiscountAmount"));
        foreach (var name in new[] { "CartLinePricingDto", "ProductQuotePricingDto" })
            Assert.That(storefront.Components.Schemas[name].Properties.Keys, Does.Contain("lineDiscountAmount"));
        Assert.That(storefront.Components.Schemas["CartTransferDto"].Properties.Keys, Does.Contain("sourceRemoved"));
        foreach (var route in new[] { "/cart/items", "/cart/total", "/wishlist/items" })
            Assert.That(storefront.Paths["/api/storefront/v1" + route].Operations[OperationType.Get].Deprecated, Is.True);
        var notifications = storefront.Paths["/api/storefront/v1/notifications"].Operations[OperationType.Get];
        Assert.That(notifications.Parameters.Select(x => x.Name), Does.Contain("isRead").And.Contain("page").And.Contain("pageSize"));
        var markRead = storefront.Paths["/api/storefront/v1/notifications/{id}/read"].Operations[OperationType.Put];
        Assert.That(markRead.RequestBody, Is.Null);
        Assert.That(markRead.Responses.Keys, Does.Contain("204").And.Contain("404").And.Not.Contain("200"));
        Assert.That(storefront.Paths["/api/storefront/v1/notifications/read-all"].Operations[OperationType.Put].Responses.Keys, Does.Contain("204").And.Not.Contain("200"));
        Assert.That(storefront.Components.Schemas["CustomerNotificationDto"].Properties.Keys,
            Is.EquivalentTo(new[] { "id", "type", "title", "message", "createdOnUtc", "readOnUtc", "orderId", "productId", "shoppingListId", "shoppingListItemId" }));
        Assert.That(storefront.Components.Schemas["NotificationUnreadCountDto"].Properties.Keys, Does.Contain("unreadCount"));
        var cancel = storefront.Paths["/api/storefront/v1/orders/{id}/cancel"].Operations[OperationType.Post];
        Assert.That(cancel.RequestBody, Is.Null);
        Assert.That(cancel.Responses.Keys, Does.Contain("200").And.Contain("404").And.Contain("409").And.Contain("503"));
        Assert.That(storefront.Components.Schemas["OrderCancellationDto"].Properties.Keys, Does.Contain("orderId").And.Contain("orderStatus"));
        var reorder = storefront.Paths["/api/storefront/v1/orders/{id}/reorder"].Operations[OperationType.Post];
        Assert.That(reorder.Responses.Keys, Does.Contain("200").And.Not.Contain("204"));
        Assert.That(storefront.Components.Schemas["OrderProductPreviewDto"].Properties.Keys, Does.Contain("sku").And.Contain("thumbnailUrl"));
        Assert.That(storefront.Paths["/api/storefront/v1/orders/{id}/returns"].Operations[OperationType.Post].Responses.Keys, Does.Contain("201").And.Not.Contain("200"));
        Assert.That(storefront.Paths["/api/storefront/v1/checkout/sessions/{id}"].Operations[OperationType.Delete].Responses.Keys, Does.Contain("204").And.Not.Contain("200"));
        Assert.That(storefront.Paths["/api/storefront/v1/checkout/sessions/{id}/delivery-slot"].Operations[OperationType.Delete].Parameters.Single(x => x.Name == "revision").Required, Is.True);
        Assert.That(storefront.Paths["/api/storefront/v1/orders/{orderId}/payments"].Operations[OperationType.Post].Parameters.Single(x => x.Name == "Idempotency-Key").Required, Is.True);
    }
}
