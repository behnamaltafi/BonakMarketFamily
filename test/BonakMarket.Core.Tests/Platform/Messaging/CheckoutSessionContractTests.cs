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
        foreach (var method in new[] { "Start", "Current", "Get", "SetAddresses", "ShippingOptions", "SetShipping", "DeliverySlots", "SetDeliverySlot", "ClearDeliverySlot", "PaymentMethods", "SetPayment" })
            Assert.That(type.GetMethod(method).IsDefined(typeof(PublicCatalogAttribute), true), Is.False, method);
    }

    [Test]
    public void Confirmation_actions_preserve_routes_binding_and_response_contract()
    {
        var controller = typeof(CheckoutSessionsController);
        var confirm = controller.GetMethod(nameof(CheckoutSessionsController.Confirm));
        var confirmation = controller.GetMethod(nameof(CheckoutSessionsController.Confirmation));

        Assert.Multiple(() =>
        {
            Assert.That(controller.GetCustomAttributes(typeof(RouteAttribute), false).Cast<RouteAttribute>()
                .Select(x => x.Template), Is.EquivalentTo(new[] { "api/storefront/v1/checkout/sessions" }));
            Assert.That(confirm.GetCustomAttributes(typeof(HttpPostAttribute), false).Cast<HttpPostAttribute>()
                .Select(x => x.Template), Is.EquivalentTo(new[] { "{id:guid}/confirm" }));
            Assert.That(confirmation.GetCustomAttributes(typeof(HttpGetAttribute), false).Cast<HttpGetAttribute>()
                .Select(x => x.Template), Is.EquivalentTo(new[] { "{id:guid}/confirmation" }));
            Assert.That(confirm.ReturnType, Is.EqualTo(typeof(Task<ActionResult<CheckoutConfirmationDto>>)));
            Assert.That(confirmation.ReturnType, Is.EqualTo(typeof(Task<ActionResult<CheckoutConfirmationDto>>)));
            Assert.That(confirm.GetParameters().Single(x => x.Name == "input").ParameterType, Is.EqualTo(typeof(ConfirmCheckoutRequest)));
            Assert.That(confirm.GetParameters().Single(x => x.Name == "input")
                .IsDefined(typeof(FromBodyAttribute), false), Is.True);
            Assert.That(confirm.GetParameters().Single(x => x.Name == "key")
                .GetCustomAttributes(typeof(FromHeaderAttribute), false).Cast<FromHeaderAttribute>()
                .Single().Name, Is.EqualTo("Idempotency-Key"));
            Assert.That(typeof(ConfirmCheckoutRequest).GetProperties().Select(x => x.Name),
                Is.EquivalentTo(new[] { "Revision", "ExpectedOrderTotal", "CurrencyCode", "CartFingerprint", "AcceptTerms" }));
            Assert.That(typeof(CheckoutConfirmationDto).GetProperties().Select(x => x.Name),
                Is.EquivalentTo(new[] { "SessionId", "Status", "OrderId", "OrderNumber", "PaymentStatus", "RequiresReconciliation" }));
        });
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
