using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using NUnit.Framework;
using BonakMarket.StorefrontApi.Controllers;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public class CartStateContractTests
{
    [Test]
    public void Cart_and_wishlist_return_state_not_arrays()
    {
        Assert.That(typeof(CartController).GetMethod(nameof(CartController.Get)).ReturnType,
            Is.EqualTo(typeof(Task<ActionResult<CartStateDto>>)));
        Assert.That(typeof(WishlistController).GetMethod(nameof(WishlistController.Get)).ReturnType,
            Is.EqualTo(typeof(Task<ActionResult<WishlistStateDto>>)));
        Assert.That(typeof(CartController).GetMethod(nameof(CartController.ToWishlist)).ReturnType,
            Is.EqualTo(typeof(Task<ActionResult<CartTransferDto>>)));
        Assert.That(typeof(WishlistController).GetMethod(nameof(WishlistController.ToCart)).ReturnType,
            Is.EqualTo(typeof(Task<ActionResult<CartTransferDto>>)));
    }

    [Test]
    public void Reorder_returns_cart_and_all_cart_mutations_return_snapshots()
    {
        Assert.That(typeof(OrdersController).GetMethod(nameof(OrdersController.ReOrder)).ReturnType,
            Is.EqualTo(typeof(Task<ActionResult<CartStateDto>>)));
        foreach (var name in new[] { "Add", "Update", "Delete", "ApplyCoupon", "RemoveCoupon", "Merge",
            "ApplyGiftCard", "RemoveGiftCard", "ClearGiftCards", "RewardPoints" })
            Assert.That(typeof(CartController).GetMethod(name).ReturnType,
                Is.EqualTo(typeof(Task<ActionResult<CartStateDto>>)), name);
        foreach (var name in new[] { "Add", "Update", "Delete" })
            Assert.That(typeof(WishlistController).GetMethod(name).ReturnType,
                Is.EqualTo(typeof(Task<ActionResult<WishlistStateDto>>)), name);
    }

    [Test]
    public void Reorder_delta_counts_only_root_quantities_and_preserves_existing_cart()
    {
        var order = new[] { new OrderItem { ProductId = 37, Quantity = 2 },
            new OrderItem { ProductId = 37, Quantity = 1 } };
        var before = new[] { new CartItemDto(1, 37, 5, true, null) };
        CartLineDto Line(int id, int quantity, int? parentId = null) =>
            new(id, 37, quantity, true, parentId, null, null, null, null, null,
                Array.Empty<int>(), null, "available", Array.Empty<CartVariantDto>(), null,
                new CartLineActionsDto(true, true, true), Array.Empty<string>());
        Assert.That(ReorderCartDelta.HasShortage(order, before, new[] { Line(1, 8) }), Is.False);
        Assert.That(ReorderCartDelta.HasShortage(order, before, new[] { Line(1, 7), Line(2, 1, 1) }), Is.True);
        Assert.That(ReorderCartDelta.HasShortage(order, before, new[] { Line(1, 5) }), Is.True);
    }

    [TestCase(null, null, false)]
    [TestCase(null, false, true)]
    [TestCase(1, null, true)]
    [TestCase(0, null, false)]
    [TestCase(1001, true, false)]
    public void Update_requires_quantity_or_active(int? quantity, bool? active, bool expected)
    {
        var dto = new UpdateCartItem { Quantity = quantity, Active = active };
        Assert.That(Validator.TryValidateObject(dto, new ValidationContext(dto), new List<ValidationResult>(), true),
            Is.EqualTo(expected));
    }

    [Test]
    public void Revision_is_deterministic_and_changes_with_quantity()
    {
        var first = CartSnapshotRevision.Create(new { Id = 1, Quantity = 2 });
        Assert.That(first.Length, Is.EqualTo(64));
        Assert.That(CartSnapshotRevision.Create(new { Id = 1, Quantity = 2 }), Is.EqualTo(first));
        Assert.That(CartSnapshotRevision.Create(new { Id = 1, Quantity = 3 }), Is.Not.EqualTo(first));
    }

    [Test]
    public void Gift_card_response_does_not_expose_full_coupon_code()
        => Assert.That(typeof(CartGiftCardDto).GetProperties().Select(x => x.Name),
            Is.EquivalentTo(new[] { "Id", "MaskedCode", "UsableAmount", "AppliedAmount", "CurrencyCode" }));
}
