using System;
using System.Linq;
using NUnit.Framework;
using BonakMarket.Core.Checkout.ShoppingLists;

namespace BonakMarket.Core.Tests.Checkout.ShoppingLists;

[TestFixture]
public sealed class ShoppingListSelectionTests
{
    [Test]
    public void Name_key_is_trimmed_case_insensitive_and_unicode_normalized()
    {
        Assert.That(ShoppingListSelection.NameKey("  Weekly  "), Is.EqualTo(ShoppingListSelection.NameKey("weekly")));
        Assert.That(ShoppingListSelection.NameKey("Cafe\u0301"), Is.EqualTo(ShoppingListSelection.NameKey("Caf\u00e9")));
        Assert.That(ShoppingListSelection.NameKey("Weekly"), Is.Not.EqualTo(ShoppingListSelection.NameKey("Monthly")));
        Assert.That(ShoppingListSelection.NameKey("خرید هفتگی"), Has.Length.EqualTo(ShoppingListLimits.FingerprintLength));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("invalid\nname")]
    public void Invalid_name_is_rejected(string name)
    {
        var error = Assert.Throws<ShoppingListException>(() => ShoppingListSelection.NameKey(name));
        Assert.That(error.Error, Is.EqualTo(ShoppingListError.InvalidName));
    }

    [Test]
    public void Names_and_selections_have_bounded_length()
    {
        Assert.Throws<ShoppingListException>(() => ShoppingListSelection.NormalizeName(new string('x', ShoppingListLimits.MaxNameLength + 1)));
        var choices = Enumerable.Range(1, ShoppingListLimits.MaxVariants + 1).Select(i => new ShoppingListVariant(i, i)).ToArray();
        Assert.Throws<ShoppingListException>(() => ShoppingListSelection.Encode(choices));
    }

    [Test]
    public void Selection_is_canonical_and_round_trips()
    {
        var first = new ShoppingListVariant(3, 5);
        var second = new ShoppingListVariant(2, 8);
        var encoded = ShoppingListSelection.Encode([first, second]);

        Assert.That(encoded, Is.EqualTo(ShoppingListSelection.Encode([second, first])));
        Assert.That(ShoppingListSelection.Decode(encoded), Is.EqualTo(new[] { second, first }));
        Assert.That(ShoppingListSelection.Encode([]), Is.EqualTo("[]"));
        Assert.That(ShoppingListSelection.Fingerprint(encoded), Has.Length.EqualTo(ShoppingListLimits.FingerprintLength));
    }

    [Test]
    public void Duplicate_or_non_positive_variant_ids_are_rejected()
    {
        Assert.Throws<ShoppingListException>(() => ShoppingListSelection.Encode([new(1, 2), new(1, 2)]));
        Assert.Throws<ShoppingListException>(() => ShoppingListSelection.Encode([new(0, 2)]));
        Assert.Throws<ShoppingListException>(() => ShoppingListSelection.Encode([new(1, 0)]));
    }
}
