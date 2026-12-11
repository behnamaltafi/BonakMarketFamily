#nullable enable

using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Query;

namespace BonakMarket;

public static partial class StringExtensions
{
    private static readonly Regex PersianWhitespace = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex PersianJoiner = new(@"(?<=[\u0600-\u06FF])\u200D+(?=[\u0600-\u06FF])", RegexOptions.Compiled);
    private static readonly char[] PersianFormatControls = ['\u061C', '\u200E', '\u200F', '\u202A', '\u202B', '\u202C', '\u202D', '\u202E', '\u2066', '\u2067', '\u2068', '\u2069', '\uFEFF'];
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
        ("\u0623", "\u0627"), ("\u0625", "\u0627"), ("\u0671", "\u0627"),
        ("\u0624", "\u0648"), ("\u0626", "\u06CC"), ("\u0629", "\u0647"), ("\u06C0", "\u0647"),
        ("\u0640", ""), ("\u200C", ""), ("\u200D", ""), ("\u200B", ""), ("\u00A0", ""),
        ("\u202F", ""), ("\u2007", ""), (" ", ""), ("\t", ""), ("\r", ""), ("\n", ""),
        .. PersianFormatControls.Select(c => (c.ToString(), string.Empty)),
        ("\u064B", ""), ("\u064C", ""), ("\u064D", ""), ("\u064E", ""),
        ("\u064F", ""), ("\u0650", ""), ("\u0651", ""), ("\u0652", ""), ("\u0654", ""), ("\u0655", ""), ("\u0670", "")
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
            .Replace('\u200B', ' ')
            .Replace('\u00A0', ' ');

        foreach (char control in PersianFormatControls)
        {
            normalized = normalized.Replace(control.ToString(), string.Empty);
        }

        return PersianWhitespace.Replace(PersianJoiner.Replace(normalized, string.Empty), " ").Trim()
            .Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// Folds a plain Persian search term using the same character rules as the relational search expression.
    /// </summary>
    public static string NormalizePersianSearch(this string? value)
        => ApplyPersianReplacements(value.NormalizePersianText() ?? string.Empty, PersianSearchReplacements);

    /// <summary>
    /// Identifies simple Persian catalog search terms without changing advanced search syntax.
    /// </summary>
    public static bool IsPlainPersianSearch(this string? term)
    {
        if (string.IsNullOrEmpty(term))
        {
            return false;
        }

        var normalized = term.NormalizePersianText();
        return normalized.Length > 0 &&
            (normalized.Any(c => c >= '\u0600' && c <= '\u06FF' && char.IsLetter(c)) ||
             term.Any(c => c is >= '\u0660' and <= '\u0669' or >= '\u06F0' and <= '\u06F9')) &&
            normalized.All(c => char.IsLetterOrDigit(c) || char.IsWhiteSpace(c) || c == '\u200C' ||
                c is >= '\u064B' and <= '\u065F' or '\u0670') &&
            ApplyPersianReplacements(normalized, PersianSearchReplacements).Length > 0;
    }

    /// <summary>
    /// Builds a SQL-translatable search value using standard string replacements.
    /// Stored presentation forms must be canonicalized before querying.
    /// </summary>
    public static Expression<Func<string, string>> PersianSearchValueExpression(string? searchTerm = null)
    {
        var parameter = Expression.Parameter(typeof(string), "value");
        Expression body = Expression.Coalesce(parameter, Expression.Constant(string.Empty));
        var replace = typeof(string).GetMethod(nameof(string.Replace), [typeof(string), typeof(string)])!;

        foreach (var (from, to) in PersianSearchReplacements)
        {
            // Single-character substitutions cannot affect a match when their result is absent from the term.
            // Keep the expensive per-row replacements limited to the characters relevant to this query.
            if (searchTerm != null && to.Length > 0 && !searchTerm.Contains(to, StringComparison.Ordinal))
            {
                continue;
            }

            body = Expression.Call(body, replace, Expression.Constant(from), Expression.Constant(to));
        }

        return Expression.Lambda<Func<string, string>>(body, parameter);
    }

    /// <summary>
    /// Inlines the relational normalization expression into a field selector without client evaluation.
    /// </summary>
    public static Expression<Func<T, string>> PersianSearchValueExpression<T>(
        Expression<Func<T, string>> field, string? searchTerm = null)
    {
        var normalize = PersianSearchValueExpression(searchTerm);
        var body = ReplacingExpressionVisitor.Replace(normalize.Parameters[0], field.Body, normalize.Body);
        return Expression.Lambda<Func<T, string>>(body, field.Parameters);
    }

    [return: NotNullIfNotNull(nameof(value))]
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
