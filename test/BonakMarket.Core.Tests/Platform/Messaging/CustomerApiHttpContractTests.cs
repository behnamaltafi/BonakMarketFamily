using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Messaging;
using BonakMarket.Core.Security;
using BonakMarket.Core.Stores;
using BonakMarket.Engine.Modularity;
using BonakMarket.Identity.Controllers;
using BonakMarket.Identity.Configuration;
using BonakMarket.Identity.Filters;
using BonakMarket.Identity.Security;
using BonakMarket.Identity.Serialization;
using BonakMarket.Identity.Services;
using BonakMarket.Identity.Swagger;
using BonakMarket.Json;
using BonakMarket.StorefrontApi.Controllers;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Serialization;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.StorefrontApi.Swagger;
using BonakMarket.Test.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.Platform.Messaging;

/// <summary>Compares responses from the customer MVC pipeline to both modules' published OpenAPI documents.</summary>
[TestFixture]
public sealed class CustomerApiHttpContractTests
{
    private const string Refresh = "/api/identity/v1/auth/refresh";
    private const string Notifications = "/api/storefront/v1/notifications";
    private WebApplication _app;
    private HttpClient _client;
    private JsonElement _identity;
    private JsonElement _storefront;

    /// <summary>Runs Kestrel on an ephemeral loopback port with isolated token and notification services.</summary>
    [OneTimeSetUp]
    public async Task StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Configuration["Identity:RequireHttps"] = "false";
        builder.Configuration["Identity:EnableSwagger"] = "true";
        builder.Configuration["StorefrontApi:EnableSwagger"] = "true";
        builder.Configuration["StorefrontApi:EnableGuestCart"] = "true";
        var services = builder.Services;
        services.AddCustomerApiErrors();
        services.AddControllers()
            .AddJsonOptions(options => options.JsonSerializerOptions.ApplyFrom(SmartJsonOptions.Default))
            .ConfigureApplicationPartManager(parts =>
            {
                parts.ApplicationParts.Clear();
                parts.ApplicationParts.Add(new AssemblyPart(typeof(AuthApiController).Assembly));
                parts.ApplicationParts.Add(new AssemblyPart(typeof(StorefrontController).Assembly));
            });
        services.AddIdentityJson();
        services.AddStorefrontJson();
        services.AddIdentitySwagger();
        services.AddStorefrontSwagger();
        AddTestServices(services);

        _app = builder.Build();
        _app.UseExceptionHandler("/Error");
        _app.UseIdentitySwagger(_app.Environment, Mock.Of<IModuleCatalog>());
        _app.UseStorefrontSwagger(_app.Environment);
        _app.UseRouting();
        _app.UseMiddleware<CustomerApiBearerMiddleware>();
        _app.UseMiddleware<GuestCartMiddleware>();
        _app.MapControllers();
        await _app.StartAsync();
        _client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(_app.Urls.Single())
        };
        _identity = await _client.GetFromJsonAsync<JsonElement>("/docs/identity/identity/swagger.json");
        _storefront = await _client.GetFromJsonAsync<JsonElement>("/docs/storefront/storefront/swagger.json");
    }

    private static void AddTestServices(IServiceCollection services)
    {
        var customer = new Customer { Id = 17, Active = true };
        var tokens = new Mock<IMobileApiTokenService>();
        tokens.SetupGet(x => x.IsEnabled).Returns(true);
        tokens.Setup(x => x.ValidateAsync("verified", It.IsAny<CancellationToken>())).ReturnsAsync(customer);
        tokens.Setup(x => x.RefreshAsync("valid", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MobileApiTokenPair("access", "refresh", 600));
        tokens.Setup(x => x.RefreshAsync("exception", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("private exception text"));
        var otp = new Mock<ISmsOtpLoginService>();
        otp.Setup(x => x.IsEnabledAsync()).ReturnsAsync(true);
        otp.Setup(x => x.RequestMobileChallengeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OtpFlowException("otp_resend_too_soon", 37));
        otp.Setup(x => x.RequestMobileChallengeAsync("+989121234567", It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-challenge");
        otp.Setup(x => x.GetOtpSettingsAsync()).ReturnsAsync(new CustomerIdentitySettings());
        var permissions = new Mock<IPermissionService>();
        permissions.Setup(x => x.AuthorizeAsync(It.IsAny<string>(), customer, false)).ReturnsAsync(true);
        var notifications = new Mock<ICustomerNotificationService>();
        notifications.Setup(x => x.UnreadCountAsync(customer, 1, It.IsAny<CancellationToken>())).ReturnsAsync(3);

        services.AddSingleton(tokens.Object);
        services.AddSingleton(otp.Object);
        services.AddScoped(_ => new TestDbFactory().CreateDbContext<SmartDbContext>("Test"));
        services.AddSingleton(Mock.Of<ICustomerSessionRevoker>());
        services.AddSingleton(Mock.Of<IWorkContext>(x => x.CurrentCustomer == customer));
        services.AddSingleton(Mock.Of<IStoreContext>(x => x.CurrentStore == new Store { Id = 1 }));
        services.AddSingleton(permissions.Object);
        services.AddSingleton(notifications.Object);
        services.AddSingleton(Mock.Of<ILocalizationService>());
        services.AddScoped<StorefrontRequestContext>();
        services.AddScoped<CustomerNotificationFacade>();
    }

    /// <summary>Releases the client and the isolated host.</summary>
    [OneTimeTearDown]
    public async Task StopAsync()
    {
        _client?.Dispose();
        if (_app != null)
            await _app.DisposeAsync();
    }

    /// <summary>Both serializers must retain the successful response shape.</summary>
    [TestCase("""{"RefreshToken":"valid"}""")]
    [TestCase("""{"refreshToken":"valid"}""")]
    public async Task Successful_responses_match_their_published_schemas(string input)
    {
        var token = await SendAsync(Refresh, 200, json: input);
        Assert.That(token.GetProperty("expiresIn").GetInt32(), Is.EqualTo(600));
        Assert.That(token.TryGetProperty("ExpiresIn", out _), Is.False);
        var count = await SendAsync(Notifications + "/unread-count", 200, bearer: "verified");
        Assert.That(count.GetProperty("unreadCount").GetInt32(), Is.EqualTo(3));
    }

    /// <summary>Checks the actual OTP success response and both request spellings under native host JSON settings.</summary>
    [TestCase("""{"Phone":"09121234567"}""")]
    [TestCase("""{"phone":"09121234567"}""")]
    public async Task Otp_challenge_uses_camel_case_for_both_input_spellings(string input)
    {
        var body = await SendAsync("/api/identity/v1/auth/sms/request", 200, json: input);
        Assert.That(body.EnumerateObject().Select(x => x.Name),
            Is.EquivalentTo(new[] { "challengeId", "expiresIn", "resendAfter", "maskedPhone" }));
        Assert.That(body.GetProperty("challengeId").GetString(), Is.EqualTo("test-challenge"));
        Assert.That(body.GetProperty("expiresIn").GetInt32(), Is.EqualTo(300));
    }

    /// <summary>Verifies action, authorization filter, bearer and guest middleware error responses.</summary>
    [Test]
    public async Task Authentication_failures_preserve_their_specific_codes()
    {
        await SendAsync(Refresh, 401, "invalid_refresh_token", json: """{"RefreshToken":"invalid"}""");
        await SendAsync(Notifications, 401, "authentication_required");
        await SendAsync(Notifications, 401, "invalid_access_token", bearer: "malformed", language: "fa");
        await SendAsync("/api/storefront/v1/cart", 401, "guest_cart_token_required", language: "fa");
    }

    /// <summary>Early bearer and guest failures share the same envelope and preserve their security headers.</summary>
    [TestCase("fa")]
    [TestCase("en")]
    public async Task Middleware_errors_share_the_customer_contract(string language)
    {
        var bearer = await SendAsync(Notifications, 401, "invalid_access_token", bearer: "malformed",
            language: language, challenge: "Bearer");
        var guest = await SendAsync("/api/storefront/v1/cart", 401, "guest_cart_token_required",
            language: language, challenge: "GuestCart");

        Assert.That(guest.EnumerateObject().Select(x => x.Name),
            Is.EquivalentTo(bearer.EnumerateObject().Select(x => x.Name)));
        Assert.That(guest.TryGetProperty("fieldErrors", out _), Is.False);
        Assert.That(bearer.TryGetProperty("fieldErrors", out _), Is.False);
    }

    /// <summary>Specific language preferences govern both top-level and field messages.</summary>
    [TestCase("en-US;q=0.3, fa-IR;q=0.9", "fa")]
    [TestCase("fa;q=0, *;q=1", "en")]
    [TestCase("en;q=0", "fa")]
    [TestCase("fa;q=0", "en")]
    [TestCase("fr, en-GB", "en")]
    public async Task Language_preferences_apply_to_business_field_errors(string acceptLanguage, string language)
    {
        var problem = await SendAsync("/api/identity/v1/auth/sms/request", 400, "invalid_phone",
            json: """{"Phone":"invalid"}""", language: language, acceptLanguage: acceptLanguage);
        var field = problem.GetProperty("fieldErrors").EnumerateArray().Single();
        Assert.That(field.GetProperty("field").GetString(), Is.EqualTo("phone"));
        Assert.That(field.GetProperty("code").GetString(), Is.EqualTo("invalid_phone"));
        Assert.That(field.GetProperty("message").GetString(), Is.EqualTo(problem.GetProperty("message").GetString()));
    }

    /// <summary>Clients that omit Accept-Language still receive a Persian display message.</summary>
    [Test]
    public async Task Missing_language_defaults_to_persian()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Refresh)
        {
            Content = new StringContent("""{"RefreshToken":"invalid"}""", Encoding.UTF8, "application/json")
        };
        using var response = await _client.SendAsync(request);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        var message = _identity.GetProperty("x-error-catalog").GetProperty("invalid_refresh_token").GetProperty("fa");
        Assert.That(problem.GetProperty("message").GetString(), Is.EqualTo(message.GetString()));
    }

    /// <summary>Quota responses keep the documented delay in both the HTTP header and JSON.</summary>
    [Test]
    public async Task Sms_limit_preserves_retry_metadata()
    {
        var problem = await SendAsync("/api/identity/v1/auth/sms/request", 429, "otp_resend_too_soon",
            json: """{"Phone":"09120000000"}""", language: "fa");
        Assert.That(problem.GetProperty("retryAfter").GetInt32(), Is.EqualTo(37));
    }

    /// <summary>Unexpected failures must use the documented localized response without exception data.</summary>
    [Test]
    public async Task Exception_response_is_localized_and_safe()
    {
        var problem = await SendAsync(Refresh, 500, "internal_error", json: """{"RefreshToken":"exception"}""", language: "fa");
        Assert.That(problem.GetRawText(), Does.Not.Contain("private exception text"));
        Assert.That(problem.GetProperty("title").GetString(), Is.EqualTo("internal_error"));
        Assert.That(problem.TryGetProperty("fieldErrors", out _), Is.False);
    }

    /// <summary>Checks body and query binding, removal of legacy errors, stable field codes and translated messages.</summary>
    [TestCase(Refresh, "refreshToken", "required")]
    [TestCase(Notifications + "?page=0", "page", "out_of_range")]
    public async Task Validation_uses_wire_names_and_stable_codes_in_both_languages(string path, string field, string code)
    {
        bool identity = path == Refresh;
        async Task<JsonElement> GetErrorAsync(string language)
        {
            var problem = await SendAsync(path, 400, "validation_failed", bearer: identity ? null : "verified",
                json: identity ? "{}" : null, language: language);
            Assert.That(problem.TryGetProperty("errors", out _), Is.False);
            var error = problem.GetProperty("fieldErrors").EnumerateArray().Single();
            Assert.That(error.GetProperty("field").GetString(), Is.EqualTo(field));
            Assert.That(error.GetProperty("code").GetString(), Is.EqualTo(code));
            var catalog = (identity ? _identity : _storefront).GetProperty("x-error-catalog");
            Assert.That(error.GetProperty("message").GetString(), Is.EqualTo(catalog.GetProperty(code).GetProperty(language).GetString()));
            return error;
        }

        var english = await GetErrorAsync("en");
        var persian = await GetErrorAsync("fa");
        Assert.That(persian.GetProperty("code").GetString(), Is.EqualTo(english.GetProperty("code").GetString()));
        Assert.That(persian.GetProperty("message").GetString(), Is.Not.EqualTo(english.GetProperty("message").GetString()));
    }

    private async Task<JsonElement> SendAsync(string path, int status, string code = null,
        string bearer = null, string json = null, string language = "en", string acceptLanguage = null,
        string challenge = null)
    {
        using var request = new HttpRequestMessage(json == null ? HttpMethod.Get : HttpMethod.Post, path);
        if (json != null)
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        if (bearer != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        request.Headers.AcceptLanguage.ParseAdd(acceptLanguage ?? language);
        using var response = await _client.SendAsync(request);
        Assert.That((int)response.StatusCode, Is.EqualTo(status), path);
        if (challenge != null)
        {
            Assert.That(response.Headers.WwwAuthenticate.Select(x => x.Scheme), Is.EquivalentTo(new[] { challenge }));
            Assert.That(response.Headers.CacheControl?.NoStore, Is.True);
        }
        string mediaType = status >= 400 ? "application/problem+json" : "application/json";
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo(mediaType), path);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var document = path.StartsWith("/api/identity/", StringComparison.Ordinal) ? _identity : _storefront;
        var operation = document.GetProperty("paths").GetProperty(request.RequestUri.AbsolutePath)
            .GetProperty(request.Method.Method.ToLowerInvariant());
        var expected = operation.GetProperty("responses").GetProperty(status.ToString(CultureInfo.InvariantCulture));
        if (status == 429)
        {
            Assert.That(expected.GetProperty("headers").TryGetProperty("Retry-After", out _), Is.True);
            Assert.That(response.Headers.RetryAfter?.Delta?.TotalSeconds, Is.EqualTo(body.GetProperty("retryAfter").GetInt32()));
        }

        var schema = expected.GetProperty("content").GetProperty(mediaType).GetProperty("schema");
        if (schema.TryGetProperty("$ref", out var reference))
            schema = document.GetProperty("components").GetProperty("schemas").GetProperty(reference.GetString().Split('/')[^1]);

        foreach (var required in schema.GetProperty("required").EnumerateArray())
            Assert.That(body.TryGetProperty(required.GetString(), out _), Is.True, required.GetString());
        var properties = schema.GetProperty("properties");
        if (status == 200)
            Assert.That(body.EnumerateObject().Select(x => x.Name), Is.EquivalentTo(properties.EnumerateObject().Select(x => x.Name)));
        if (status >= 400)
        {
            Assert.That(body.GetProperty("status").GetInt32(), Is.EqualTo(status));
            Assert.That(body.GetProperty("traceId").GetString(), Is.Not.Null.And.Not.Empty);
            Assert.That(body.GetProperty("code").GetString(), Is.EqualTo(code));
            Assert.That(body.GetProperty("title").GetString(), Is.EqualTo(code));
            Assert.That(body.TryGetProperty("errors", out _), Is.False);
            Assert.That(properties.TryGetProperty("errors", out _), Is.False);
            Assert.That(expected.GetProperty("x-error-codes").EnumerateArray().Select(x => x.GetString()), Does.Contain(code));
            Assert.That(properties.GetProperty("message").GetProperty("type").GetString(), Is.EqualTo("string"));
            if (body.TryGetProperty("fieldErrors", out _))
                Assert.That(properties.GetProperty("fieldErrors").GetProperty("type").GetString(), Is.EqualTo("array"));
            var catalog = document.GetProperty("x-error-catalog");
            Assert.That(body.GetProperty("message").GetString(), Is.EqualTo(catalog.GetProperty(code).GetProperty(language).GetString()));
        }
        return body;
    }
}
