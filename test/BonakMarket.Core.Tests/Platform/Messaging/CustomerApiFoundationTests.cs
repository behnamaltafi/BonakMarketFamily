using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using NUnit.Framework;
using BonakMarket.Identity.Filters;
using BonakMarket.Identity.Models;
using BonakMarket.StorefrontApi.Models;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public class CustomerApiFoundationTests
{
    [TestCase("/api/identity/v1/me/profile", true)]
    [TestCase("/api/storefront/v1/cart", true)]
    [TestCase("/api/identity/v10/me/profile", false)]
    [TestCase("/api/sms-login/profile", false)]
    [TestCase("/odata/v1/Products", false)]
    [TestCase("/checkout", false)]
    public void Only_canonical_customer_routes_are_normalized(string path, bool expected)
        => Assert.That(CustomerApiProblemFilter.IsCanonicalPath(new PathString(path)), Is.EqualTo(expected));

    [Test]
    public void Typed_identity_error_preserves_machine_code()
    {
        var http = new DefaultHttpContext();
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(
            new BadRequestObjectResult(new IdentityCodeResponse("invalid_code")), http);
        var problem = (ProblemDetails)result.Value;
        Assert.That(result.StatusCode, Is.EqualTo(400));
        Assert.That(result.ContentTypes, Does.Contain("application/problem+json"));
        Assert.That(problem.Extensions["code"], Is.EqualTo("invalid_code"));
        Assert.That(problem.Extensions["traceId"], Is.Not.Null);
    }

    [Test]
    public void Otp_error_preserves_specific_code_and_retry_after()
    {
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(
            new ObjectResult(new OtpErrorResponse("otp_resend_too_soon", 37)) { StatusCode = 429 },
            new DefaultHttpContext());
        var problem = (ProblemDetails)result.Value;
        Assert.That(problem.Extensions["code"], Is.EqualTo("otp_resend_too_soon"));
        Assert.That(problem.Extensions["retryAfter"], Is.EqualTo(37));
    }

    [Test]
    public void Native_validation_is_projected_without_legacy_errors_and_warnings_are_preserved()
    {
        var http = new DefaultHttpContext();
        var original = new ValidationProblemDetails(new Dictionary<string, string[]> { ["quantity"] = new[] { "required" } })
            { Status = 422, Title = "cart_validation_failed" };
        original.Extensions["warnings"] = new[] { "warning" };
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(new ObjectResult(original) { StatusCode = 422 }, http);
        var problem = (ProblemDetails)result.Value;
        Assert.That(problem, Is.TypeOf<ProblemDetails>());
        Assert.That(problem.Title, Is.EqualTo("cart_validation_failed"));
        Assert.That(problem.Extensions["code"], Is.EqualTo("cart_validation_failed"));
        Assert.That(problem.Extensions.ContainsKey("warnings"), Is.True);
        Assert.That(problem.Extensions.ContainsKey("fieldErrors"), Is.True);
        Assert.That(original.Errors.ContainsKey("quantity"), Is.True);
        var json = JsonSerializer.SerializeToElement(problem);
        Assert.That(json.TryGetProperty("errors", out _), Is.False);
    }

    [TestCase("/api/identity/v1/me/profile")]
    [TestCase("/api/storefront/v1/cart")]
    public void Legacy_title_and_extension_are_not_exposed(string path)
    {
        var http = new DefaultHttpContext();
        http.Request.Path = path;
        var original = new ProblemDetails { Status = 400, Title = "Bad Request" };
        original.Extensions["errors"] = new Dictionary<string, string[]> { ["input"] = ["old text"] };
        original.Extensions["warnings"] = new[] { "warning" };
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(new BadRequestObjectResult(original), http);
        var problem = (ProblemDetails)result.Value;
        Assert.That(problem.Title, Is.EqualTo("invalid_request"));
        Assert.That(problem.Title, Is.EqualTo(problem.Extensions["code"]));
        Assert.That(problem.Extensions.ContainsKey("errors"), Is.False);
        Assert.That(problem.Extensions.ContainsKey("warnings"), Is.True);
    }

    [TestCase("/api/identity/v1/me/profile")]
    [TestCase("/api/storefront/v1/cart")]
    public void Client_errors_expose_only_public_metadata(string path)
    {
        var http = new DefaultHttpContext();
        http.Request.Path = path;
        var original = new ProblemDetails
        {
            Status = 409, Title = "conflict", Detail = "private SQL detail",
            Instance = "/internal/path", Type = "https://internal.example/secret"
        };
        original.Extensions["warnings"] = new[] { "public warning" };
        original.Extensions["blockers"] = new[] { "public blocker" };
        original.Extensions["conflicts"] = new[] { "public conflict" };
        original.Extensions["sessionId"] = "public-session";
        original.Extensions["retryAfter"] = 37;
        original.Extensions["stackTrace"] = "private stack";
        original.Extensions["fieldErrors"] = new[] { "private field data" };
        original.Extensions["message"] = "private message";
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(new ObjectResult(original) { StatusCode = 409 }, http);
        var problem = (ProblemDetails)result.Value;
        Assert.That(problem.Detail, Is.EqualTo(problem.Extensions["message"]));
        Assert.That(problem.Instance, Is.Null);
        Assert.That(problem.Type, Is.Null);
        Assert.That(problem.Extensions.Keys, Is.EquivalentTo(new[]
        {
            "code", "message", "traceId", "warnings", "blockers", "conflicts", "sessionId", "retryAfter"
        }));
        Assert.That(problem.Extensions["retryAfter"], Is.EqualTo(37));
        Assert.That(JsonSerializer.Serialize(problem), Does.Not.Contain("private").And.Not.Contain("/internal/"));
    }

    [Test]
    public void Standard_rfc_problem_type_is_preserved()
    {
        const string type = "https://tools.ietf.org/html/rfc9110#section-15.5.1";
        var original = new ProblemDetails { Status = 400, Type = type };
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(new BadRequestObjectResult(original), new DefaultHttpContext());
        Assert.That(((ProblemDetails)result.Value).Type, Is.EqualTo(type));
    }

    [Test]
    public void Successful_and_empty_responses_are_not_changed()
    {
        var http = new DefaultHttpContext();
        var result = new NoContentResult();
        Assert.That(CustomerApiProblemFilter.Normalize(result, http), Is.SameAs(result));
    }

    [Test]
    public void Empty_refresh_error_has_a_stable_code()
    {
        var http = new DefaultHttpContext();
        http.Request.Path = "/api/identity/v1/auth/refresh";
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(new UnauthorizedResult(), http);
        Assert.That(((ProblemDetails)result.Value).Extensions["code"], Is.EqualTo("invalid_refresh_token"));
    }

    [Test]
    public void Explicit_server_errors_do_not_expose_internal_details()
    {
        var http = new DefaultHttpContext();
        var original = new ProblemDetails
        {
            Status = 500,
            Title = "SQL connection failed",
            Detail = "Secret connection detail",
            Instance = "/internal/path"
        };
        original.Extensions["stackTrace"] = "Internal stack";
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(new ObjectResult(original) { StatusCode = 500 }, http);
        var problem = (ProblemDetails)result.Value;
        Assert.That(result.StatusCode, Is.EqualTo(500));
        Assert.That(problem.Title, Is.EqualTo("internal_error"));
        Assert.That(problem.Extensions["code"], Is.EqualTo("internal_error"));
        Assert.That(problem.Extensions["traceId"], Is.Not.Null);
        Assert.That(problem.Detail, Is.Null);
        Assert.That(problem.Instance, Is.Null);
        Assert.That(problem.Extensions.ContainsKey("stackTrace"), Is.False);
    }

    [Test]
    public void Exception_reexecution_never_returns_the_original_error_model()
    {
        var http = new DefaultHttpContext();
        http.Request.Path = "/Error";
        http.Features.Set<IExceptionHandlerPathFeature>(new ExceptionHandlerFeature
        {
            Path = "/api/storefront/v1/cart",
            Error = new InvalidOperationException("Internal exception detail")
        });
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(new JsonResult(new { message = "secret" }), http);
        var problem = (ProblemDetails)result.Value;
        Assert.That(result.StatusCode, Is.EqualTo(500));
        Assert.That(problem.Extensions["code"], Is.EqualTo("internal_error"));
        Assert.That(problem.Detail, Is.Null);
    }

    [Test]
    public void Status_reexecution_preserves_original_status_and_route_specific_code()
    {
        var http = new DefaultHttpContext();
        http.Request.Path = "/Error/404";
        http.Features.Set<IStatusCodeReExecuteFeature>(new TestStatusCodeReExecuteFeature
        {
            OriginalPath = "/api/identity/v1/me/addresses/123",
            OriginalStatusCode = 404
        });
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(new JsonResult(new { message = "original" }), http);
        Assert.That(result.StatusCode, Is.EqualTo(404));
        Assert.That(((ProblemDetails)result.Value).Extensions["code"], Is.EqualTo("address_not_found"));
    }

    [Test]
    public void Known_service_unavailable_code_is_preserved_without_details()
    {
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(
            new ObjectResult(new ProblemDetails { Status = 503, Title = "guest_cart_unavailable", Detail = "Internal detail" }) { StatusCode = 503 },
            new DefaultHttpContext());
        var problem = (ProblemDetails)result.Value;
        Assert.That(problem.Extensions["code"], Is.EqualTo("guest_cart_unavailable"));
        Assert.That(problem.Detail, Is.Null);
    }

    [TestCase(1, 20, 0, 0, false, false)]
    [TestCase(1, 20, 21, 2, true, false)]
    [TestCase(2, 20, 21, 2, false, true)]
    public void Page_metadata_matches_across_modules(int page, int size, int count, int pages, bool next, bool previous)
    {
        var identity = new AddressPage(Array.Empty<CustomerAddressDto>(), page, size, count);
        var storefront = new PageDto<int>(Array.Empty<int>(), page, size, count, pages);
        Assert.That(identity.TotalPages, Is.EqualTo(pages));
        Assert.That(identity.HasNextPage, Is.EqualTo(next));
        Assert.That(identity.HasPreviousPage, Is.EqualTo(previous));
        Assert.That(storefront.HasNextPage, Is.EqualTo(next));
        Assert.That(storefront.HasPreviousPage, Is.EqualTo(previous));
    }

    private sealed class TestStatusCodeReExecuteFeature : IStatusCodeReExecuteFeature
    {
        public string OriginalPath { get; set; } = string.Empty;
        public string OriginalPathBase { get; set; } = string.Empty;
        public string OriginalQueryString { get; set; }
        public int OriginalStatusCode { get; set; }
        public Endpoint Endpoint { get; set; }
        public RouteValueDictionary RouteValues { get; set; }
    }
}
