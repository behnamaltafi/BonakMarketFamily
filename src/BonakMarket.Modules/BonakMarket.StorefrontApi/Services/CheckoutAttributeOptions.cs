using System.Globalization;
using BonakMarket.Core;
using BonakMarket.Core.Catalog.Attributes;
using BonakMarket.Core.Checkout.Attributes;
using BonakMarket.Core.Checkout.Cart;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Localization;
using BonakMarket.StorefrontApi.Models;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Projects and validates native zero-effect list attributes at the Storefront boundary.</summary>
public sealed class CheckoutAttributeOptions(ICheckoutAttributeMaterializer materializer, IWorkContext work)
{
    internal async Task<CheckoutAttributesDto> ReadAsync(ShoppingCart cart, CheckoutDraft draft)
    {
        // Rule-filtered options may change once draft addresses or payment are applied.
        // Only static, zero-price and zero-weight lists are supported by this adapter.
        var attributes = await materializer.GetCheckoutAttributesAsync(cart, cart.StoreId, matchRules: false);
        if (attributes.Count > StorefrontLimits.MaxVariantChoices || attributes.Any(x => !IsSupported(x)))
            return null;

        var definitions = attributes.OrderBy(x => x.DisplayOrder).ThenBy(x => x.Id)
            .Select(x => new CheckoutAttributeOptionDto(x.Id, x.GetLocalized(a => a.Name, work.WorkingLanguage).ToString(),
                x.IsRequired, x.AttributeControlType == AttributeControlType.Checkboxes,
                x.CheckoutAttributeValues.OrderBy(v => v.DisplayOrder).ThenBy(v => v.Id)
                    .Select(v => new CheckoutAttributeValueDto(v.Id, v.GetLocalized(a => a.Name, work.WorkingLanguage).ToString(), v.IsPreSelected)).ToArray(),
                [])).ToArray();

        var result = new CheckoutAttributesDto(draft.Revision, CartSnapshotRevision.Create(definitions), false, definitions);
        return ProjectSelections(result, draft);
    }

    internal static bool IsSupported(CheckoutAttribute attribute) =>
        ProductSelection.SupportsControl(attribute.AttributeControlType) && attribute.RuleSets.Count == 0 &&
        attribute.CheckoutAttributeValues.Count is > 0 and <= StorefrontLimits.MaxPageSize &&
        attribute.CheckoutAttributeValues.All(x => x.PriceAdjustment == 0m && x.WeightAdjustment == 0m);

    internal static CheckoutAttributesDto ProjectSelections(CheckoutAttributesDto options, CheckoutDraft draft)
    {
        var current = options.ConfigurationRevision == draft.AttributeConfigurationRevision &&
            ValidChoices(options.Attributes, draft.AttributeChoices);
        return options with
        {
            Revision = draft.Revision,
            IsComplete = options.Attributes.Count == 0 ? draft.AttributeChoices == null || current : current,
            Attributes = options.Attributes.Select(x => x with
            {
                SelectedValueIds = current ? draft.AttributeChoices.Where(c => c.AttributeId == x.Id)
                    .Select(c => c.ValueId).OrderBy(id => id).ToArray() : []
            }).ToArray()
        };
    }

    internal static bool ValidChoices(IReadOnlyList<CheckoutAttributeOptionDto> definitions, IReadOnlyList<CheckoutAttributeChoice> choices)
    {
        if (choices == null || choices.Count > StorefrontLimits.MaxVariantChoices || choices.Any(x => x == null) ||
            choices.Select(x => (x.AttributeId, x.ValueId)).Distinct().Count() != choices.Count)
            return false;

        foreach (var choice in choices)
        {
            var definition = definitions.FirstOrDefault(x => x.Id == choice.AttributeId);
            if (definition == null || !definition.Values.Any(x => x.Id == choice.ValueId))
                return false;
        }

        return definitions.All(x =>
        {
            var count = choices.Count(c => c.AttributeId == x.Id);
            return (!x.Required || count > 0) && (x.Multiple || count <= 1);
        });
    }

    internal static bool SameChoices(IReadOnlyList<CheckoutAttributeChoice> first, IReadOnlyList<CheckoutAttributeChoice> second) =>
        first != null && second != null && Pairs(first).SequenceEqual(Pairs(second));

    private static IEnumerable<(int AttributeId, int ValueId)> Pairs(IEnumerable<CheckoutAttributeChoice> choices) =>
        choices.Select(x => (x.AttributeId, x.ValueId)).OrderBy(x => x.AttributeId).ThenBy(x => x.ValueId);

    internal async Task<bool> SupportsDraftAsync(ShoppingCart cart, CheckoutDraft draft)
    {
        // Preserve the existing eligibility behavior for clients that have not opted in.
        if (draft.AttributeChoices == null)
            return (await materializer.GetCheckoutAttributesAsync(cart, cart.StoreId)).Count == 0;

        var options = await ReadAsync(cart, draft);
        return options?.IsComplete == true && (draft.PreparedCartFingerprint == null ||
            MatchesNativeSelection(cart.Customer.GenericAttributes.CheckoutAttributes, draft.AttributeChoices));
    }

    internal async Task<CheckoutAttributeSelection> CreateSelectionAsync(ShoppingCart cart, CheckoutDraft draft)
    {
        var options = await ReadAsync(cart, draft);
        if (options?.IsComplete != true || draft.AttributeChoices == null)
            return null;

        var query = new ProductVariantQuery();
        foreach (var choice in draft.AttributeChoices)
        {
            query.AddCheckoutAttribute(new CheckoutAttributeQueryItem
            {
                AttributeId = choice.AttributeId,
                Value = choice.ValueId.ToString(CultureInfo.InvariantCulture)
            });
        }

        var selection = await materializer.CreateCheckoutAttributeSelectionAsync(query, cart);
        return MatchesNativeSelection(selection, draft.AttributeChoices) ? selection : null;
    }

    internal static bool MatchesNativeSelection(CheckoutAttributeSelection selection, IReadOnlyList<CheckoutAttributeChoice> choices)
    {
        if (selection == null || choices == null)
            return false;

        var actual = selection.AttributesMap.SelectMany(x => x.Value.Select(v => (AttributeId: x.Key,
            ValueId: int.TryParse(v?.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : 0)))
            .OrderBy(x => x.AttributeId).ThenBy(x => x.ValueId);
        return actual.SequenceEqual(Pairs(choices));
    }
}
