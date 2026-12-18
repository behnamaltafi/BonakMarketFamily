using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using NUnit.Framework;
using BonakMarket.Core.Messaging;
using BonakMarket.StorefrontApi;
using BonakMarket.StorefrontApi.Controllers;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class CustomerFeedbackContractTests
{
    [TestCase(CustomerFeedbackStatus.PendingAdmin, true, CustomerFeedbackStatus.PendingCustomer)]
    [TestCase(CustomerFeedbackStatus.PendingCustomer, false, CustomerFeedbackStatus.PendingAdmin)]
    [TestCase(CustomerFeedbackStatus.PendingAdmin, false, CustomerFeedbackStatus.PendingAdmin)]
    [TestCase(CustomerFeedbackStatus.PendingCustomer, true, CustomerFeedbackStatus.PendingCustomer)]
    public void Reply_sets_waiting_party(CustomerFeedbackStatus status, bool staff, CustomerFeedbackStatus expected) =>
        Assert.That(CustomerFeedbackPolicy.AfterReply(status, staff), Is.EqualTo(expected));

    [TestCase(true)]
    [TestCase(false)]
    public void Closed_thread_rejects_reply(bool staff)
    {
        var ex = Assert.Throws<CustomerFeedbackException>(() => CustomerFeedbackPolicy.AfterReply(CustomerFeedbackStatus.Closed, staff));
        Assert.That(ex.Error, Is.EqualTo(CustomerFeedbackError.Closed));
    }

    [TestCase(true, CustomerFeedbackStatus.PendingCustomer)]
    [TestCase(false, CustomerFeedbackStatus.PendingAdmin)]
    public void Reopen_sets_waiting_party(bool staff, CustomerFeedbackStatus expected) =>
        Assert.That(CustomerFeedbackPolicy.AfterReopen(staff), Is.EqualTo(expected));

    [Test]
    public void Normalize_checks_plain_text_length()
    {
        Assert.That(CustomerFeedbackPolicy.Normalize("  hello  ", 5), Is.EqualTo("hello"));
        Assert.That(CustomerFeedbackPolicy.Normalize("<b>text</b>", 20), Is.EqualTo("<b>text</b>"));
        Assert.Throws<CustomerFeedbackException>(() => CustomerFeedbackPolicy.Normalize(" ", 5));
        Assert.Throws<CustomerFeedbackException>(() => CustomerFeedbackPolicy.Normalize("abcdef", 5));
    }

    [Test]
    public void Endpoints_require_authenticated_feedback_permission()
    {
        var controller = typeof(FeedbackController);
        Assert.That(controller.GetCustomAttribute<RouteAttribute>().Template, Is.EqualTo("api/storefront/v1/me/feedbacks"));
        Assert.That(controller.GetCustomAttributes<StorefrontPermissionAttribute>().Select(x => x.Permission),
            Is.EquivalentTo(new[] { StorefrontPermissions.Feedback }));
        var actions = controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
        Assert.That(actions.Length, Is.EqualTo(6));
        foreach (var action in actions)
        {
            Assert.That(action.IsDefined(typeof(PublicCatalogAttribute), true), Is.False);
            Assert.That(action.IsDefined(typeof(AllowGuestCartAttribute), true), Is.False);
            Assert.That(action.GetParameters().Any(p => p.Name is "customerId" or "storeId" or "staff"), Is.False);
        }
    }

    [Test]
    public void Message_contract_does_not_expose_sender_identity()
    {
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(
            new FeedbackMessageDto(15, true, "Support reply", DateTime.UtcNow),
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.That(json.RootElement.EnumerateObject().Select(x => x.Name),
            Is.EquivalentTo(new[] { "id", "isStaff", "message", "createdOnUtc" }));
    }
}
