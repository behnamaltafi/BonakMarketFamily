using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using NUnit.Framework;
using Moq;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Checkout.Orders;
using System.ComponentModel.DataAnnotations;
using System.Collections.Generic;
using BonakMarket.StorefrontApi.Controllers;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public class OrderDetailsContractTests
{
    [TestCase(10, "pending")]
    [TestCase(20, "authorized")]
    [TestCase(30, "paid")]
    [TestCase(35, "partially_refunded")]
    [TestCase(40, "refunded")]
    [TestCase(50, "voided")]
    [TestCase(999, "unknown")]
    public void Payment_status_has_stable_code(int id, string code)
    {
        Assert.That(OrderStatusMapping.Payment(id).Code, Is.EqualTo(code));
        Assert.That(OrderStatusMapping.Payment(id).Id, Is.EqualTo(id));
    }

    [TestCase(0, "pending")]
    [TestCase(10, "received")]
    [TestCase(20, "authorized")]
    [TestCase(30, "repaired")]
    [TestCase(40, "refunded")]
    [TestCase(50, "rejected")]
    [TestCase(60, "cancelled")]
    [TestCase(999, "unknown")]
    public void Return_status_uses_native_ids(int id, string code)
    {
        Assert.That(OrderStatusMapping.Return(id).Id, Is.EqualTo(id));
        Assert.That(OrderStatusMapping.Return(id).Code, Is.EqualTo(code));
    }

    [Test]
    public void Localization_changes_only_title_and_pending_return_filter_is_valid()
    {
        var localization = new Mock<ILocalizationService>();
        localization.Setup(x => x.GetLocalizedEnum(OrderStatus.Pending, 0, false)).Returns("در انتظار");
        var status = OrderStatusMapping.Order((int)OrderStatus.Pending, localization.Object);
        Assert.That(status.Code, Is.EqualTo("pending"));
        Assert.That(status.Title, Is.EqualTo("در انتظار"));
        var filter = new ReturnSearchRequest { StatusId = 0 };
        Assert.That(Validator.TryValidateObject(filter, new ValidationContext(filter), new List<ValidationResult>(), true), Is.True);
    }

    [Test]
    public void Order_summary_includes_delivery_and_return_create_is_typed()
    {
        Assert.That(typeof(OrderDto).GetProperties().Select(x => x.Name),
            Does.Contain("ScheduledDeliveryStartUtc").And.Contain("ScheduledDeliveryEndUtc").And.Contain("ScheduledDeliveryTimeZoneId"));
        Assert.That(typeof(ReturnsController).GetMethod(nameof(ReturnsController.Create)).ReturnType,
            Is.EqualTo(typeof(Task<ActionResult<ReturnCreatedDto>>)));
    }

    [Test]
    public void Order_detail_keeps_existing_fields_and_adds_financials()
    {
        Assert.That(typeof(OrderDetailDto).GetProperties().Select(x => x.Name),
            Does.Contain("Financials").And.Contain("Order").And.Contain("Items"));
    }

    [Test]
    public void Payment_status_is_read_only()
    {
        var action = typeof(OrdersController).GetMethod(nameof(OrdersController.PaymentStatus));
        Assert.That(action.GetCustomAttributes(typeof(HttpGetAttribute), false), Is.Not.Empty);
        Assert.That(action.ReturnType, Is.EqualTo(typeof(Task<ActionResult<OrderPaymentStatusDto>>)));
    }
}
