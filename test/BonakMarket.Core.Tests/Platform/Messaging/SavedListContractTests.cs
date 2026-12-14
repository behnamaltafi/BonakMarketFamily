using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using BonakMarket.Core.Checkout.ShoppingLists;
using BonakMarket.Core.Security;
using BonakMarket.StorefrontApi;
using BonakMarket.StorefrontApi.Controllers;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class SavedListContractTests
{
    [Test]
    public void New_routes_require_customer_wishlist_permissions_and_never_accept_guests()
    {
        var controller = typeof(SavedListsController);
        Assert.That(controller.GetCustomAttribute<RouteAttribute>().Template, Is.EqualTo("api/storefront/v1/saved-lists"));
        var permissions = controller.GetCustomAttributes<StorefrontPermissionAttribute>().Select(x => x.Permission);
        Assert.That(permissions, Is.EquivalentTo(new[] { StorefrontPermissions.Wishlist, Permissions.Cart.AccessWishlist }));

        foreach (var method in controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            Assert.That(method.IsDefined(typeof(AllowGuestCartAttribute), true), Is.False);
            Assert.That(method.IsDefined(typeof(PublicCatalogAttribute), true), Is.False);
        }

        foreach (var name in new[] { nameof(SavedListsController.CopyItem), nameof(SavedListsController.CopyAll) })
        {
            var cartPermissions = controller.GetMethod(name).GetCustomAttributes<StorefrontPermissionAttribute>().Select(x => x.Permission);
            Assert.That(cartPermissions, Is.EquivalentTo(new[] { StorefrontPermissions.Cart, Permissions.Cart.AccessShoppingCart }));
        }
    }

    [Test]
    public void Existing_wishlist_and_cart_contracts_are_preserved()
    {
        Assert.That(typeof(WishlistController).GetMethod(nameof(WishlistController.Get)).ReturnType,
            Is.EqualTo(typeof(Task<ActionResult<WishlistStateDto>>)));
        Assert.That(typeof(CartController).GetMethod(nameof(CartController.Get)).ReturnType,
            Is.EqualTo(typeof(Task<ActionResult<CartStateDto>>)));
        Assert.That(typeof(SavedListsController).GetMethod(nameof(SavedListsController.CopyAll)).ReturnType,
            Is.EqualTo(typeof(Task<ActionResult<SavedListCopyResultDto>>)));
    }

    [Test]
    public void Notification_preferences_require_all_three_explicit_values()
    {
        Assert.That(Valid(new SavedListNotificationPreferencesRequest()), Is.False);
        Assert.That(Valid(new SavedListNotificationPreferencesRequest { BackInStock = true, PriceDrop = false }), Is.False);
        Assert.That(Valid(new SavedListNotificationPreferencesRequest
            { BackInStock = false, PriceDrop = false, Discount = false }), Is.True);
        Assert.That(typeof(SavedListsController).GetMethod(nameof(SavedListsController.GetNotificationPreferences))
            .GetCustomAttribute<HttpGetAttribute>().Template, Is.EqualTo("{listId:int}/notifications"));
        Assert.That(typeof(SavedListsController).GetMethod(nameof(SavedListsController.SetNotificationPreferences))
            .GetCustomAttribute<HttpPutAttribute>().Template, Is.EqualTo("{listId:int}/notifications"));
    }

    [TestCase(0, false)]
    [TestCase(1, true)]
    [TestCase(1000, true)]
    [TestCase(1001, false)]
    public void Saved_quantity_matches_existing_cart_boundary(int quantity, bool valid)
    {
        Assert.That(Valid(new SavedListQuantityRequest { Quantity = quantity }), Is.EqualTo(valid));
        Assert.That(Valid(new AddCartItem { ProductId = 1, Quantity = quantity }), Is.EqualTo(valid));
    }

    [Test]
    public void Named_list_and_adapter_registration_are_bounded_and_scoped()
    {
        Assert.That(Valid(new SavedListNameRequest { Name = "Weekly" }), Is.True);
        Assert.That(Valid(new SavedListNameRequest { Name = new string('x', ShoppingListLimits.MaxNameLength + 1) }), Is.False);
        Assert.That(Valid(new SavedListNameRequest { Name = "" }), Is.False);

        var services = new ServiceCollection();
        new BonakMarket.StorefrontApi.Startup().ConfigureServices(services, null);
        Assert.That(services.Single(x => x.ServiceType == typeof(SavedListFacade)).Lifetime, Is.EqualTo(ServiceLifetime.Scoped));
    }

    private static bool Valid(object value) =>
        Validator.TryValidateObject(value, new ValidationContext(value), new List<ValidationResult>(), true);
}
