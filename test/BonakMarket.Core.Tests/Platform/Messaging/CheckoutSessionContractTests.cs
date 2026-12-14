using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using NUnit.Framework;
using BonakMarket.StorefrontApi.Controllers;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public class CheckoutSessionContractTests
{
    [Test]
    public void Draft_session_actions_are_authenticated_and_return_typed_state()
    {
        var type = typeof(CheckoutSessionsController);
        Assert.That(type.GetMethod(nameof(CheckoutSessionsController.Start)).ReturnType,
            Is.EqualTo(typeof(Task<ActionResult<CheckoutSessionDto>>)));
        foreach (var method in new[] { "Start", "Current", "Get", "SetAddresses", "ShippingOptions", "SetShipping", "DeliverySlots", "SetDeliverySlot", "ClearDeliverySlot", "PaymentMethods", "SetPayment", "Attributes", "SetAttributes" })
            Assert.That(type.GetMethod(method).IsDefined(typeof(PublicCatalogAttribute), true), Is.False, method);
    }

    [TestCase("addresses", false, false, false, "addresses")]
    [TestCase("deliverySlot", false, false, false, "deliverySlot")]
    [TestCase("review", true, false, true, "prepareReview")]
    [TestCase("review", true, true, true, "readReview")]
    [TestCase("review", true, false, false, "browserCheckout")]
    [TestCase("restart", false, true, false, "restart")]
    public void Next_action_distinguishes_review_browser_and_restart(string step, bool ready, bool prepared,
        bool eligible, string expected)
    {
        Assert.That(CheckoutSessionState.NextAction(step, ready, prepared, eligible, null), Is.EqualTo(expected));
        Assert.That(CheckoutSessionState.NextAction(step, ready, prepared, eligible, Guid.NewGuid()),
            Is.EqualTo("recoverConfirmation"));
    }

    [Test]
    public void Abandon_requires_the_current_revision()
    {
        var revision = typeof(CheckoutSessionsController).GetMethod(nameof(CheckoutSessionsController.Abandon))
            .GetParameters().Single(x => x.Name == "revision");
        Assert.That(revision.IsDefined(typeof(BindRequiredAttribute), false), Is.True);
        Assert.That(revision.IsDefined(typeof(System.ComponentModel.DataAnnotations.RangeAttribute), false), Is.True);
    }

    [TestCase("placed", true, false, "viewOrder")]
    [TestCase("rejected", false, false, "restartCheckout")]
    [TestCase("requiresReconciliation", false, true, "pollConfirmation")]
    public void Confirmation_action_never_infers_payment_success(string status, bool hasOrder, bool reconcile, string next)
    {
        var result = new CheckoutConfirmationDto(Guid.NewGuid(), status, hasOrder ? 37 : null, null, null, reconcile);
        Assert.That(result.NextAction, Is.EqualTo(next));
    }

    [TestCase(0, false)]
    [TestCase(1, true)]
    public void Address_selection_requires_revision(int revision, bool expected)
    {
        var input = new CheckoutAddressesRequest { Revision = revision, BillingAddressId = 1 };
        Assert.That(Validator.TryValidateObject(input, new ValidationContext(input),
            new List<ValidationResult>(), true), Is.EqualTo(expected));
    }

    [TestCase(0, 1, false)]
    [TestCase(1, 0, false)]
    [TestCase(1, 1, true)]
    public void Delivery_selection_requires_revision_and_positive_slot_id(int revision, int slotId, bool expected)
    {
        var input = new CheckoutDeliverySlotRequest { Revision = revision, DeliverySlotId = slotId };
        Assert.That(Validator.TryValidateObject(input, new ValidationContext(input),
            new List<ValidationResult>(), true), Is.EqualTo(expected));
        Assert.That(typeof(CheckoutDeliverySlotRequest).GetProperties().Select(x => x.Name),
            Is.EquivalentTo(new[] { "Revision", "DeliverySlotId" }));
    }

    [Test]
    public void Payment_selection_does_not_accept_customer_or_payment_credentials()
        => Assert.That(typeof(CheckoutPaymentSelectionRequest).GetProperties().Select(x => x.Name),
            Is.EquivalentTo(new[] { "Revision", "SystemName" }));

    [TestCase(1, "provider", 100, true)]
    [TestCase(1, "PROVIDER", 100, true)]
    [TestCase(2, "provider", 100, false)]
    [TestCase(1, "other", 100, false)]
    [TestCase(1, "provider", 101, false)]
    [TestCase(1, null, 100, false)]
    public void Selected_shipping_matches_only_the_native_identity_and_rate(int id, string provider, int rate, bool expected)
    {
        var selected = new CheckoutShippingOptionDto(1, "Provider", "Name", "Description", 100m);
        Assert.That(CheckoutOptions.MatchesSelectedShipping(selected, id, provider, rate), Is.EqualTo(expected));
    }

    [Test]
    public void Shipping_rate_is_a_required_precondition()
    {
        var input = new CheckoutShippingSelectionRequest { Revision = 1, Provider = "Provider", ShippingMethodId = 1 };
        Assert.That(Validator.TryValidateObject(input, new ValidationContext(input),
            new List<ValidationResult>(), true), Is.False);
        input.ObservedRate = 0;
        Assert.That(Validator.TryValidateObject(input, new ValidationContext(input),
            new List<ValidationResult>(), true), Is.False);
        input.CurrencyCode = "IRT";
        Assert.That(Validator.TryValidateObject(input, new ValidationContext(input),
            new List<ValidationResult>(), true), Is.True);
    }
}
