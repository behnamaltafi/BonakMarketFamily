using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using NUnit.Framework;
using BonakMarket.StorefrontApi.Controllers;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public class FreeShippingProgressContractTests
{
    [Test]
    public void Progress_is_an_additive_read_only_typed_endpoint()
    {
        var action = typeof(CartController).GetMethod(nameof(CartController.FreeShipping));
        Assert.That(action.ReturnType, Is.EqualTo(typeof(Task<ActionResult<FreeShippingProgressDto>>)));
        Assert.That(action.GetCustomAttributes(typeof(HttpGetAttribute), true).Length, Is.EqualTo(1));
    }

    [TestCase(100, 0, 100, false)]
    [TestCase(100, 99, 1, false)]
    [TestCase(100, 100, 0, false)]
    [TestCase(100, 101, 0, true)]
    public void Progress_uses_the_exclusive_native_threshold(int threshold, int subtotal, int remaining, bool exceeded)
    {
        var result = CartStateReader.ThresholdProgress(threshold, subtotal);
        Assert.That(result.Remaining, Is.EqualTo((decimal)remaining));
        Assert.That(result.Exceeded, Is.EqualTo(exceeded));
    }
}
