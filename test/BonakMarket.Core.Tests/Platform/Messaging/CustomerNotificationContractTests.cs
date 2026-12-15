using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using BonakMarket.Core.Messaging;
using BonakMarket.StorefrontApi;
using BonakMarket.StorefrontApi.Controllers;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class CustomerNotificationContractTests
{
    [Test]
    public void Notification_endpoints_are_private_and_reuse_order_access()
    {
        var controller = typeof(NotificationsController);
        Assert.That(controller.GetCustomAttribute<RouteAttribute>().Template, Is.EqualTo("api/storefront/v1/notifications"));
        Assert.That(controller.GetCustomAttributes<StorefrontPermissionAttribute>().Select(x => x.Permission),
            Is.EquivalentTo(new[] { StorefrontPermissions.Notifications, StorefrontPermissions.Orders }));

        foreach (var method in controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            Assert.That(method.IsDefined(typeof(PublicCatalogAttribute), true), Is.False);
            Assert.That(method.IsDefined(typeof(AllowGuestCartAttribute), true), Is.False);
            Assert.That(method.GetParameters().Any(p => p.Name is "customerId" or "storeId"), Is.False);
        }

        Assert.That(controller.GetMethod(nameof(NotificationsController.List)).ReturnType,
            Is.EqualTo(typeof(Task<ActionResult<PageDto<CustomerNotificationDto>>>)));
        Assert.That(controller.GetMethod(nameof(NotificationsController.UnreadCount)).ReturnType,
            Is.EqualTo(typeof(Task<ActionResult<NotificationUnreadCountDto>>)));
    }

    [Test]
    public void Contract_uses_native_paging_and_explicit_json_shape()
    {
        var filter = new NotificationSearchRequest();
        Assert.That(filter.Page, Is.EqualTo(1));
        Assert.That(filter.PageSize, Is.EqualTo(20));
        Assert.That(filter.IsRead, Is.Null);

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(
            new CustomerNotificationDto(1, "order_placed", "Order placed", "Your order has been recorded.",
                DateTime.UtcNow, null, 37), new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.That(json.RootElement.EnumerateObject().Select(x => x.Name),
            Is.EquivalentTo(new[] { "id", "type", "title", "message", "createdOnUtc", "readOnUtc", "orderId" }));
        Assert.That(json.RootElement.GetProperty("readOnUtc").ValueKind, Is.EqualTo(JsonValueKind.Null));

        var services = new ServiceCollection();
        new BonakMarket.StorefrontApi.Startup().ConfigureServices(services, null);
        Assert.That(services.Single(x => x.ServiceType == typeof(CustomerNotificationFacade)).Lifetime, Is.EqualTo(ServiceLifetime.Scoped));
    }

    [Test]
    public void Product_notification_extends_contract_without_changing_order_json()
    {
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(
            new CustomerNotificationDto(1, "back_in_stock", "Available", "Check product", DateTime.UtcNow, null, null)
            {
                ProductId = 42
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.That(json.RootElement.GetProperty("productId").GetInt32(), Is.EqualTo(42));
        Assert.That(json.RootElement.GetProperty("orderId").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [Test]
    public void Stock_channel_endpoints_require_private_permissions_and_no_client_owner()
    {
        var controller = typeof(StockNotificationChannelsController);
        Assert.That(controller.GetCustomAttribute<RouteAttribute>().Template,
            Is.EqualTo("api/storefront/v1/stock-subscriptions/{productId:int}/channel"));
        Assert.That(controller.GetCustomAttributes<StorefrontPermissionAttribute>().Select(x => x.Permission),
            Is.EquivalentTo(new[] { StorefrontPermissions.StockSubscriptions, StorefrontPermissions.Notifications, StorefrontPermissions.Orders }));
        foreach (var method in controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            Assert.That(method.IsDefined(typeof(PublicCatalogAttribute), true), Is.False);
            Assert.That(method.IsDefined(typeof(AllowGuestCartAttribute), true), Is.False);
            Assert.That(method.GetParameters().Any(p => p.Name is "customerId" or "storeId"), Is.False);
        }
    }

    [TestCase("email", true)]
    [TestCase("in_app", true)]
    [TestCase("sms", true)]
    [TestCase("push", false)]
    [TestCase("SMS", false)]
    [TestCase(null, false)]
    public void Stock_channel_codes_are_explicit(string code, bool valid)
        => Assert.That(StockNotificationChannelFacade.TryChannel(code, out _), Is.EqualTo(valid));

    [Test]
    public void List_notification_has_additive_subject_fields()
    {
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(
            new CustomerNotificationDto(1, "shopping_list_price_drop", "Price", "Check list", DateTime.UtcNow, null, null)
            {
                ProductId = 42, ShoppingListId = 12, ShoppingListItemId = 33
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.That(json.RootElement.GetProperty("shoppingListId").GetInt32(), Is.EqualTo(12));
        Assert.That(json.RootElement.GetProperty("shoppingListItemId").GetInt32(), Is.EqualTo(33));
        Assert.That(json.RootElement.GetProperty("productId").GetInt32(), Is.EqualTo(42));
    }

    [TestCase(CustomerNotificationKind.ShoppingListBackInStock, "shopping_list_back_in_stock")]
    [TestCase(CustomerNotificationKind.ShoppingListPriceDrop, "shopping_list_price_drop")]
    [TestCase(CustomerNotificationKind.ShoppingListDiscount, "shopping_list_discount")]
    [TestCase(CustomerNotificationKind.BackInStock, "back_in_stock")]
    [TestCase(CustomerNotificationKind.OrderPlaced, "order_placed")]
    [TestCase(CustomerNotificationKind.PaymentConfirmed, "payment_confirmed")]
    [TestCase(CustomerNotificationKind.OrderShipped, "order_shipped")]
    [TestCase(CustomerNotificationKind.OrderDelivered, "order_delivered")]
    [TestCase(CustomerNotificationKind.OrderCancelled, "order_cancelled")]
    public void Codes_are_stable(CustomerNotificationKind kind, string code) =>
        Assert.That(NotificationKindMapping.Code(kind), Is.EqualTo(code));
}
