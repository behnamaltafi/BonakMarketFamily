using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using BonakMarket.Core.Localization;
using BonakMarket.Identity.Filters;
using BonakMarket.StorefrontApi.Filters;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public class CustomerApiWarningLocalizationTests
{
    [Test]
    public void Native_quantity_warning_preserves_the_numeric_limit_in_persian()
    {
        var localizer = CreateLocalizer();
        var result = localizer.Translate(new[] { "The minimum quantity allowed for purchase is 12." });
        Assert.That(result.Warnings.Single(), Is.EqualTo("حداقل تعداد مجاز برای خرید 12 است."));
        Assert.That(result.Messages, Is.EqualTo(result.Warnings));
    }

    [Test]
    public void Stable_codes_and_unknown_text_are_handled_separately()
    {
        var result = CreateLocalizer().Translate(new[] { "cart_empty", "Internal provider detail: password", "future_warning" });
        Assert.That(result.Warnings[0], Is.EqualTo("cart_empty"));
        Assert.That(result.Warnings[2], Is.EqualTo("future_warning"));
        Assert.That(result.Messages.All(x => System.Text.RegularExpressions.Regex.IsMatch(x, @"[\u0600-\u06FF]")), Is.True);
        Assert.That(result.Warnings[1], Does.Not.Contain("password"));
        Assert.That(result.Messages[2], Does.Not.Contain("future_warning"));
    }

    [Test]
    public void Native_warning_does_not_echo_arbitrary_placeholder_text()
    {
        var result = CreateLocalizer().Translate(new[] { "The minimum quantity allowed for purchase is <script>secret</script>." });
        Assert.That(result.Messages.Single(), Does.Not.Contain("secret"));
        Assert.That(result.Messages.Single(), Does.Not.Contain("<"));
    }

    [Test]
    public void Problem_normalization_keeps_blocker_codes_and_localizes_warnings_without_native_services()
    {
        var problem = new ProblemDetails { Status = 422, Title = "checkout_not_ready" };
        problem.Extensions["blockers"] = new[] { "cart_empty", "authentication_required" };
        problem.Extensions["warnings"] = new[] { "cart_validation_failed", "Sensitive database detail" };
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(new UnprocessableEntityObjectResult(problem), new DefaultHttpContext());
        var normalized = (ProblemDetails)result.Value;
        Assert.That(normalized.Extensions["blockers"], Is.EqualTo(new[] { "cart_empty", "authentication_required" }));
        Assert.That((IReadOnlyList<string>)normalized.Extensions["blockerMessages"], Has.Count.EqualTo(2));
        var warnings = (IReadOnlyList<string>)normalized.Extensions["warnings"];
        Assert.That(warnings[0], Is.EqualTo("cart_validation_failed"));
        Assert.That(warnings[1], Does.Not.Contain("Sensitive"));
        Assert.That((IReadOnlyList<string>)normalized.Extensions["warningMessages"], Has.Count.EqualTo(2));
    }

    [Test]
    public void Cart_response_localization_does_not_modify_original_revision_or_blocker_codes()
    {
        var original = new CartStateDto("revision", [], new CartSummaryDto(0, 0, 0, null,
            null, null, null, null, null, null, null, null, null, null, null, null, null),
            null, [], false, new CartCheckoutDto(false, false, new[] { "cart_empty" }),
            new[] { "credit_balance_requires_native_checkout" });
        var before = CartSnapshotRevision.Create(original);
        var filter = new StorefrontMessageFilter(new Lazy<CustomerApiWarningLocalizer>(CreateLocalizer));
        var localized = (CartStateDto)filter.Localize(original);
        Assert.That(localized.Revision, Is.EqualTo(original.Revision));
        Assert.That(localized.Checkout.Blockers, Is.EqualTo(original.Checkout.Blockers));
        Assert.That(localized.Warnings, Is.EqualTo(original.Warnings));
        Assert.That(localized.WarningMessages, Has.Count.EqualTo(1));
        Assert.That(localized.Checkout.BlockerMessages, Has.Count.EqualTo(1));
        Assert.That(original.WarningMessages, Is.Null);
        Assert.That(CartSnapshotRevision.Create(original), Is.EqualTo(before));
    }

    [Test]
    public void Optional_display_fields_do_not_enter_unlocalized_revision_payload()
    {
        var dto = new CartCheckoutDto(false, false, new[] { "cart_empty" });
        var oldShape = new { dto.CanStart, dto.ShippingRequired, dto.Blockers };
        Assert.That(JsonSerializer.Serialize(dto), Is.EqualTo(JsonSerializer.Serialize(oldShape)));
        Assert.That(CartSnapshotRevision.Create(dto), Is.EqualTo(CartSnapshotRevision.Create(oldShape)));
    }

    private static CustomerApiWarningLocalizer CreateLocalizer()
    {
        var languages = new Mock<ILanguageService>();
        languages.Setup(x => x.GetAllLanguages(true, 0, false)).Returns(new List<Language>
        {
            new() { Id = 1, LanguageCulture = "fa-IR" },
            new() { Id = 2, LanguageCulture = "en-US" }
        });
        var localization = new Mock<ILocalizationService>();
        localization.Setup(x => x.GetResource("ShoppingCart.MinimumQuantity", 1, false, "", true))
            .Returns("حداقل تعداد مجاز برای خرید {0} است.");
        localization.Setup(x => x.GetResource("ShoppingCart.MinimumQuantity", 2, false, "", true))
            .Returns("The minimum quantity allowed for purchase is {0}.");
        return new CustomerApiWarningLocalizer(localization.Object, languages.Object,
            NullLogger<CustomerApiWarningLocalizer>.Instance);
    }
}
