#nullable enable

using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Text;
using System.Text.RegularExpressions;

namespace BonakMarket;

public static partial class StringExtensions
{
    private static readonly Regex PersianWhitespace = new(@"\s+", RegexOptions.Compiled);
    private static readonly (string From, string To)[] PersianLetterReplacements =
    [
        ("\u064A", "\u06CC"),
        ("\u0649", "\u06CC"),
        ("\u0643", "\u06A9")
    ];

    private static readonly (string From, string To)[] PersianDigitReplacements =
        Enumerable.Range(0, 10).SelectMany(i => new[]
        {
            (((char)('\u0660' + i)).ToString(), ((char)('0' + i)).ToString()),
            (((char)('\u06F0' + i)).ToString(), ((char)('0' + i)).ToString())
        }).ToArray();

    private static readonly (string From, string To)[] PersianSearchReplacements =
    [
        .. PersianLetterReplacements,
        .. PersianDigitReplacements,
        ("\u0640", ""), ("\u200C", ""), ("\u200B", ""), ("\u00A0", ""), (" ", ""),
        ("\uFEFF", ""),
        ("\u064B", ""), ("\u064C", ""), ("\u064D", ""), ("\u064E", ""),
        ("\u064F", ""), ("\u0650", ""), ("\u0651", ""), ("\u0652", ""), ("\u0670", "")
    ];

    /// <summary>
    /// Converts Arabic-Indic and Persian digits to ASCII without modifying other characters.
    /// </summary>
    [return: NotNullIfNotNull(nameof(value))]
    public static string? NormalizeDigits(this string? value)
        => ApplyPersianReplacements(value, PersianDigitReplacements);

    /// <summary>
    /// Canonicalizes Persian plain-text catalog names, preserving half spaces and meaningful marks.
    /// Do not use for identifiers, HTML, URLs, or translations in other languages.
    /// </summary>
    [return: NotNullIfNotNull(nameof(value))]
    public static string? NormalizePersianText(this string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        // Compatibility normalization is intentionally limited to Arabic presentation forms.
        var text = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            if (c is >= '\uFB50' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFC')
            {
                text.Append(c.ToString().Normalize(NormalizationForm.FormKC));
            }
            else
            {
                text.Append(c);
            }
        }

        var normalized = ApplyPersianReplacements(text.ToString().Normalize(NormalizationForm.FormC), PersianLetterReplacements)
            .NormalizeDigits()
            .Replace("\u0640", string.Empty)
            .Replace("\uFEFF", string.Empty)
            .Replace('\u200B', ' ')
            .Replace('\u00A0', ' ');

        return PersianWhitespace.Replace(normalized, " ").Trim();
    }

    /// <summary>
    /// Folds a plain Persian search term using the same character rules as the relational search expression.
    /// </summary>
    public static string NormalizePersianSearch(this string? value)
        => ApplyPersianReplacements(value.NormalizePersianText() ?? string.Empty, PersianSearchReplacements);

    /// <summary>
    /// Builds a SQL-translatable search value using standard string replacements.
    /// Stored presentation forms must be canonicalized before querying.
    /// </summary>
    public static Expression<Func<string, string>> PersianSearchValueExpression()
    {
        var parameter = Expression.Parameter(typeof(string), "value");
        Expression body = Expression.Coalesce(parameter, Expression.Constant(string.Empty));
        var replace = typeof(string).GetMethod(nameof(string.Replace), [typeof(string), typeof(string)])!;

        foreach (var (from, to) in PersianSearchReplacements)
        {
            body = Expression.Call(body, replace, Expression.Constant(from), Expression.Constant(to));
        }

        return Expression.Lambda<Func<string, string>>(body, parameter);
    }

    private static string? ApplyPersianReplacements(string? value, IEnumerable<(string From, string To)> replacements)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        foreach (var (from, to) in replacements)
        {
            value = value.Replace(from, to);
        }

        return value;
    }
}
