using System;
using System.Collections.Generic;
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
    public void Native_validation_errors_and_warnings_are_preserved()
    {
        var http = new DefaultHttpContext();
        var original = new ValidationProblemDetails(new Dictionary<string, string[]> { ["quantity"] = new[] { "required" } })
            { Status = 422, Title = "cart_validation_failed" };
        original.Extensions["warnings"] = new[] { "warning" };
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(new ObjectResult(original) { StatusCode = 422 }, http);
        Assert.That(result.Value, Is.SameAs(original));
        Assert.That(original.Extensions["code"], Is.EqualTo("cart_validation_failed"));
        Assert.That(original.Extensions.ContainsKey("warnings"), Is.True);
        Assert.That(original.Errors.ContainsKey("quantity"), Is.True);
        Assert.That(original.Errors["quantity"][0], Does.Not.EqualTo("required"));
        Assert.That(((Dictionary<string, string[]>)original.Extensions["errorCodes"])["quantity"], Is.EqualTo(new[] { "required" }));
    }

    [Test]
    public void Validation_range_is_localized_without_echoing_input()
    {
        var original = new ValidationProblemDetails(new Dictionary<string, string[]>
        {
            ["Revision"] = new[] { "The field Revision must be between 1 and 2147483647." },
            ["City"] = new[] { "invalid_city" },
            ["Other"] = new[] { "Internal exception secret" }
        }) { Status = 400 };
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(new BadRequestObjectResult(original), new DefaultHttpContext());
        var problem = (ValidationProblemDetails)result.Value;
        Assert.That(problem.Errors["Revision"][0], Does.Contain("2147483647").And.Not.Contain("The field"));
        Assert.That(problem.Errors["City"][0], Is.Not.EqualTo("invalid_city"));
        Assert.That(problem.Errors["Other"][0], Does.Not.Contain("secret"));
        Assert.That(((Dictionary<string, string[]>)problem.Extensions["errorCodes"])["City"], Is.EqualTo(new[] { "invalid_city" }));
    }

    [Test]
    public void Middleware_errors_have_a_localized_detail_and_stable_code()
    {
        var problem = CustomerApiProblemFilter.CreateProblem(new DefaultHttpContext(), 422, "shipping_option_unavailable");
        Assert.That(problem.Title, Is.EqualTo("shipping_option_unavailable"));
        Assert.That(problem.Extensions["code"], Is.EqualTo("shipping_option_unavailable"));
        Assert.That(problem.Detail, Does.Match(@"[\u0600-\u06FF]"));
    }

    [Test]
    public void Unknown_error_code_uses_safe_localized_fallback()
    {
        var problem = CustomerApiProblemFilter.CreateProblem(new DefaultHttpContext(), 409, "future_error_code");
        Assert.That(problem.Extensions["code"], Is.EqualTo("future_error_code"));
        Assert.That(problem.Detail, Does.Match(@"[\u0600-\u06FF]"));
        Assert.That(problem.Detail, Does.Not.Contain("future_error_code"));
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
        Assert.That(problem.Detail, Is.Not.Null.And.Not.Empty);
        Assert.That(problem.Detail, Does.Not.Contain("Internal"));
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
        Assert.That(problem.Detail, Is.Not.Null.And.Not.Empty);
        Assert.That(problem.Detail, Does.Not.Contain("Internal"));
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
        Assert.That(problem.Detail, Is.Not.Null.And.Not.Empty);
        Assert.That(problem.Detail, Does.Not.Contain("Internal"));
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
