using System;
using System.Linq;
using NUnit.Framework;
using BonakMarket.Core.Catalog.Attributes;
using BonakMarket.Core.Checkout.Attributes;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public class CheckoutAttributesContractTests
{
    private static CheckoutAttributeChoice Choice(int attribute, int value) => new() { AttributeId = attribute, ValueId = value };

    private static CheckoutAttributeOptionDto[] Definitions() =>
        [new(1, "Paper invoice", true, false, [new(11, "Yes", false), new(12, "No", true)], [])];

    [Test]
    public void Explicit_valid_choice_is_required_and_foreign_values_are_rejected()
    {
        var definitions = Definitions();
        Assert.That(CheckoutAttributeOptions.ValidChoices(definitions, []), Is.False);
        Assert.That(CheckoutAttributeOptions.ValidChoices(definitions, [Choice(1, 11)]), Is.True);
        Assert.That(CheckoutAttributeOptions.ValidChoices(definitions, [Choice(1, 12)]), Is.True);
        Assert.That(CheckoutAttributeOptions.ValidChoices(definitions, [Choice(2, 11)]), Is.False);
        Assert.That(CheckoutAttributeOptions.ValidChoices(definitions, [Choice(1, 99)]), Is.False);
        Assert.That(CheckoutAttributeOptions.ValidChoices(definitions, [Choice(1, 11), Choice(1, 12)]), Is.False);
        Assert.That(CheckoutAttributeOptions.ValidChoices(definitions, [Choice(1, 11), Choice(1, 11)]), Is.False);
    }

    [Test]
    public void Configuration_change_invalidates_the_previous_selection()
    {
        var draft = CheckoutDraft.Create("cart", DateTime.UtcNow) with
        {
            AttributeChoices = [Choice(1, 12)], AttributeConfigurationRevision = "old"
        };
        var current = new CheckoutAttributesDto(1, "new", false, Definitions());
        Assert.That(CheckoutAttributeOptions.ProjectSelections(current, draft).IsComplete, Is.False);
        Assert.That(CheckoutAttributeOptions.ProjectSelections(current, draft).Attributes.Single().SelectedValueIds, Is.Empty);
        Assert.That(CheckoutAttributeOptions.ProjectSelections(current, draft with
        {
            AttributeConfigurationRevision = "new"
        }).Attributes.Single().SelectedValueIds, Is.EqualTo(new[] { 12 }));
    }

    [Test]
    public void Native_selection_must_match_exactly()
    {
        var selection = new CheckoutAttributeSelection("");
        selection.AddAttributeValue(1, 11);
        Assert.That(CheckoutAttributeOptions.MatchesNativeSelection(selection, [Choice(1, 11)]), Is.True);
        Assert.That(CheckoutAttributeOptions.MatchesNativeSelection(selection, [Choice(1, 12)]), Is.False);
        selection.AddAttributeValue(2, 12);
        Assert.That(CheckoutAttributeOptions.MatchesNativeSelection(selection, [Choice(1, 11)]), Is.False);
    }

    [Test]
    public void Nonzero_adjustments_and_nonlist_controls_are_not_supported()
    {
        var attribute = new CheckoutAttribute { AttributeControlType = AttributeControlType.RadioList };
        var value = new CheckoutAttributeValue { Id = 11 };
        attribute.CheckoutAttributeValues.Add(value);
        Assert.That(CheckoutAttributeOptions.IsSupported(attribute), Is.True);
        value.PriceAdjustment = 1;
        Assert.That(CheckoutAttributeOptions.IsSupported(attribute), Is.False);
        value.PriceAdjustment = 0;
        value.WeightAdjustment = 1;
        Assert.That(CheckoutAttributeOptions.IsSupported(attribute), Is.False);
        value.WeightAdjustment = 0;
        attribute.AttributeControlType = AttributeControlType.TextBox;
        Assert.That(CheckoutAttributeOptions.IsSupported(attribute), Is.False);
    }
}
