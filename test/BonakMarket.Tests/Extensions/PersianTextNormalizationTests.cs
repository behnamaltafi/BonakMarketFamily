#nullable enable

using NUnit.Framework;

namespace BonakMarket.Tests.Extensions;

[TestFixture]
public class PersianTextNormalizationTests
{
    [TestCase("شير كم‌چرب ٩۰۰", "شیر کم‌چرب 900")]
    [TestCase("  كــــاله   ", "کاله")]
    [TestCase("ﻣﺎﺳﺖ ﻻ", "ماست لا")]
    [TestCase("موسى\u00A0كريم\uFEFF", "موسی کریم")]
    [TestCase("آب\u200Bميوه", "آب میوه")]
    [TestCase("قهوهٔ ترک", "قهوهٔ ترک")]
    [TestCase("شير\u200Dكم‌چرب\u200F", "شیرکم‌چرب")]
    [TestCase("👩‍🍳 قهوه", "👩‍🍳 قهوه")]
    [TestCase("مؤمن", "مؤمن")]
    [TestCase("Café ½ ™", "Café ½ ™")]
    [TestCase(null, null)]
    [TestCase("", "")]
    public void StorageIsCanonicalAndIdempotent(string? input, string? expected)
    {
        var actual = input.NormalizePersianText();
        Assert.That(actual, Is.EqualTo(expected));
        Assert.That(actual.NormalizePersianText(), Is.EqualTo(actual));
    }

    [TestCase("شير كم‌چرب ٩۰۰", "شیرکمچرب900")]
    [TestCase("شِير كَم چرب ۹۰۰", "شیرکمچرب900")]
    [TestCase("شير كم چرب", "شیرکمچرب")]
    [TestCase("مؤمن", "مومن")]
    [TestCase("قهوهٔ ترك", "قهوهترک")]
    [TestCase("کالا\t۹۰۰", "کالا900")]
    [TestCase(null, "")]
    public void RelationalSearchExpressionMatchesInMemoryRules(string? input, string expected)
    {
        var normalize = StringExtensions.PersianSearchValueExpression().Compile();
        Assert.That(input.NormalizePersianSearch(), Is.EqualTo(expected));
        Assert.That(normalize(input!), Is.EqualTo(expected));
        var optimized = StringExtensions.PersianSearchValueExpression(expected).Compile();
        Assert.That(optimized(input!), Is.EqualTo(expected));
    }

    [TestCase("شير كم‌چرب ٩۰۰", true)]
    [TestCase("ﻣﺎﺳﺖ", true)]
    [TestCase("۱۲٣", true)]
    [TestCase("123", false)]
    [TestCase("milk", false)]
    [TestCase("شیر-کم‌چرب", false)]
    [TestCase("شیر*", false)]
    [TestCase("شیر 👩‍🍳", false)]
    [TestCase("ـ", false)]
    [TestCase(" ", false)]
    [TestCase(null, false)]
    public void PlainPersianSearchPreservesNativeSyntaxBoundary(string? input, bool expected)
        => Assert.That(input.IsPlainPersianSearch(), Is.EqualTo(expected));

    [TestCase("۰۱۲۳۴۵۶۷۸۹")]
    [TestCase("٠١٢٣٤٥٦٧٨٩")]
    public void AllLocalizedDigitsUseTheSameAsciiMapping(string input)
        => Assert.That(input.NormalizeDigits(), Is.EqualTo("0123456789"));

    [Test]
    public void DigitsDoNotModifyIdentifiersExceptDigits()
    {
        Assert.That("A-۱۲٣".NormalizeDigits(), Is.EqualTo("A-123"));
        Assert.That("۱۲٣".NormalizeDigits().NormalizeDigits(), Is.EqualTo("123"));
    }
}
