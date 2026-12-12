using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BonakMarket.Core.Checkout.ShoppingLists;

/// <summary>Canonicalizes stored names and selections without storing any price information.</summary>
public static class ShoppingListSelection
{
    /// <summary>Validates and normalizes a customer-visible list name.</summary>
    public static string NormalizeName(string name)
    {
        name = name?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > ShoppingListLimits.MaxNameLength ||
            name.Any(char.IsControl))
            throw new ShoppingListException(ShoppingListError.InvalidName);

        return name;
    }

    /// <summary>Builds a collation-independent key for case-insensitive name uniqueness.</summary>
    public static string NameKey(string name)
    {
        try
        {
            return Fingerprint(NormalizeName(name).Normalize(NormalizationForm.FormKC).ToUpperInvariant());
        }
        catch (ArgumentException)
        {
            throw new ShoppingListException(ShoppingListError.InvalidName);
        }
    }

    /// <summary>Serializes a bounded, order-independent set of numeric variant choices.</summary>
    public static string Encode(IReadOnlyList<ShoppingListVariant> choices)
    {
        choices ??= [];
        if (choices.Count > ShoppingListLimits.MaxVariants ||
            choices.Any(x => x.VariantAttributeId <= 0 || x.ValueId <= 0) ||
            choices.Distinct().Count() != choices.Count)
            throw new ShoppingListException(ShoppingListError.InvalidSelection);

        string value = JsonSerializer.Serialize(choices.OrderBy(x => x.VariantAttributeId).ThenBy(x => x.ValueId).ToArray());
        if (value.Length > ShoppingListLimits.MaxSelectionLength)
            throw new ShoppingListException(ShoppingListError.InvalidSelection);
        return value;
    }

    /// <summary>Reads the canonical numeric selection stored by the service.</summary>
    public static ShoppingListVariant[] Decode(string value)
    {
        var choices = JsonSerializer.Deserialize<ShoppingListVariant[]>(value);
        if (choices == null || !string.Equals(Encode(choices), value, StringComparison.Ordinal))
            throw new ShoppingListException(ShoppingListError.InvalidSelection);
        return choices;
    }

    /// <summary>Builds a fixed-width, ASCII selection fingerprint.</summary>
    public static string Fingerprint(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
