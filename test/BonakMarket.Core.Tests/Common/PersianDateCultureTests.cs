using System;
using System.Globalization;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.Common;

[TestFixture]
public class PersianDateCultureTests
{
    [TestCase("1403/12/30", 2025, 3, 20)]
    [TestCase("1405/1/1", 2026, 3, 21)]
    [TestCase("1405/1/31", 2026, 4, 20)]
    public void Persian_form_dates_round_trip_to_Gregorian_DateTime(string input, int year, int month, int day)
    {
        var culture = new CultureInfo("fa-IR", false);
        Assert.That(culture.DateTimeFormat.Calendar, Is.TypeOf<PersianCalendar>());

        var value = DateTime.ParseExact(input, "yyyy/M/d", culture);
        Assert.That(value, Is.EqualTo(new DateTime(year, month, day)));
        Assert.That(value.ToString("yyyy/M/d", culture), Is.EqualTo(input));
        Assert.That(value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Is.EqualTo(new DateTime(year, month, day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
    }

    [Test]
    public void Persian_non_leap_year_rejects_thirtieth_of_Esfand()
    {
        var culture = new CultureInfo("fa-IR", false);
        Assert.That(DateTime.TryParseExact("1404/12/30", "yyyy/M/d", culture,
            DateTimeStyles.None, out _), Is.False);
    }
}
