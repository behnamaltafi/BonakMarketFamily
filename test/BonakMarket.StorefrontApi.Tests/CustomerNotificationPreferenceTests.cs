using System;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using BonakMarket.Core.Messaging;
using BonakMarket.StorefrontApi.Controllers;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.StorefrontApi;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class CustomerNotificationPreferenceTests
{
    [Test]
    public void Native_attribute_defaults_and_ambiguous_data_are_safe()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CustomerNotificationPreferenceStorage.ReadValue([]), Is.True);
            Assert.That(CustomerNotificationPreferenceStorage.ReadValue(["false"]), Is.False);
            Assert.That(CustomerNotificationPreferenceStorage.ReadValue(["True"]), Is.True);
            Assert.That(CustomerNotificationPreferenceStorage.ReadValue(["invalid"]), Is.Null);
            Assert.That(CustomerNotificationPreferenceStorage.ReadValue(["true", "false"]), Is.Null);
            Assert.That(CustomerNotificationPreferenceStorage.ReadValue(["true", "true"]), Is.Null);
        });
    }

    [Test]
    public void Endpoints_require_customer_permissions_and_accept_no_owner_identifiers()
    {
        var controller = typeof(NotificationPreferencesController);
        Assert.That(controller.GetCustomAttribute<RouteAttribute>().Template,
            Is.EqualTo("api/storefront/v1/notifications/preferences"));
        Assert.That(controller.GetCustomAttributes<StorefrontPermissionAttribute>().Select(x => x.Permission),
            Is.EquivalentTo(new[] { StorefrontPermissions.Notifications, StorefrontPermissions.Orders }));
        foreach (var method in controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            Assert.That(method.IsDefined(typeof(PublicCatalogAttribute), true), Is.False);
            Assert.That(method.IsDefined(typeof(AllowGuestCartAttribute), true), Is.False);
            Assert.That(method.GetParameters().Any(x => x.Name is "customerId" or "storeId"), Is.False);
        }
        Assert.That(controller.GetMethod(nameof(NotificationPreferencesController.Set))
            .GetCustomAttribute<HttpPutAttribute>().Template, Is.EqualTo("{category}/{channel}"));
    }

    [Test]
    public void Request_requires_explicit_boolean_and_only_supported_rules_are_accepted()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Valid(new NotificationPreferenceRequest()), Is.False);
            Assert.That(Valid(new NotificationPreferenceRequest { Enabled = false }), Is.True);
            Assert.That(Valid(new NotificationPreferenceRequest { Enabled = true }), Is.True);
            Assert.That(CustomerNotificationPreferenceFacade.Supports("order_status", "in_app"), Is.True);
            Assert.That(CustomerNotificationPreferenceFacade.Supports("order_status", "sms"), Is.True);
            Assert.That(CustomerNotificationPreferenceFacade.Supports("order_status", "email"), Is.False);
            Assert.That(CustomerNotificationPreferenceFacade.Supports("stock", "in_app"), Is.False);
        });
    }

    [Test]
    public void Preference_contract_is_additive_and_facade_is_scoped()
    {
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(
            new NotificationPreferencesDto([new("order_status", "in_app", true, false)]),
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var item = json.RootElement.GetProperty("items")[0];
        Assert.That(item.EnumerateObject().Select(x => x.Name),
            Is.EquivalentTo(new[] { "category", "channel", "enabled", "allowedByStorePolicy" }));
        Assert.That(item.GetProperty("enabled").GetBoolean(), Is.True);
        Assert.That(item.GetProperty("allowedByStorePolicy").GetBoolean(), Is.False);
        var services = new ServiceCollection();
        new BonakMarket.StorefrontApi.Startup().ConfigureServices(services, null);
        Assert.That(services.Single(x => x.ServiceType == typeof(CustomerNotificationPreferenceFacade)).Lifetime,
            Is.EqualTo(ServiceLifetime.Scoped));
    }

    private static bool Valid(NotificationPreferenceRequest request)
        => Validator.TryValidateObject(request, new ValidationContext(request), null, true);
}
