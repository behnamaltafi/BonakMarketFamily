using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NUnit.Framework;
using BonakMarket.Identity.Filters;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class CustomerApiShippingLocalizationTests
{
    [TestCase("Checkout.DeliverySlotRequired", "delivery_slot_required")]
    [TestCase("Checkout.DeliverySlotUnavailable", "delivery_slot_unavailable")]
    [TestCase("Checkout.ShippingOptionCouldNotBeLoaded", "shipping_unavailable")]
    [TestCase("Admin.System.Warnings.NoShipmentItems", "shipping_no_items")]
    public void Missing_native_translation_still_returns_specific_message(string nativeKey, string code)
    {
        var problem = new ProblemDetails { Status = 422, Title = "checkout_native_validation_failed" };
        problem.Extensions["warnings"] = new[] { nativeKey };
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(new UnprocessableEntityObjectResult(problem), new DefaultHttpContext());
        var normalized = (ProblemDetails)result.Value;
        var warnings = (System.Collections.Generic.IReadOnlyList<string>)normalized.Extensions["warningMessages"];
        Assert.That(warnings.Single(), Is.EqualTo(CustomerApiWarningLocalizer.CodeMessage(code)));
        Assert.That(warnings.Single(), Does.Not.Contain(nativeKey));
    }

    [TestCase("shipping_option_unavailable", 422)]
    [TestCase("shipping_rate_changed", 409)]
    [TestCase("delivery_reservation_conflict", 409)]
    [TestCase("delivery_scheduling_retry_required", 503)]
    [TestCase("delivery_slot_unavailable", 409)]
    [TestCase("delivery_slot_required_or_expired", 422)]
    public void Shipping_error_codes_and_http_status_are_preserved(string code, int status)
    {
        var problem = CustomerApiProblemFilter.CreateProblem(new DefaultHttpContext(), status, code);
        Assert.That(problem.Status, Is.EqualTo(status));
        Assert.That(problem.Extensions["code"], Is.EqualTo(code));
        Assert.That(problem.Detail, Does.Match(@"[\u0600-\u06FF]"));
        Assert.That(problem.Detail, Is.Not.EqualTo(CustomerApiWarningLocalizer.CodeMessage("request_failed")));
    }
}
