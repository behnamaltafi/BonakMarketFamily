using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;

namespace BonakMarket.Core.Common.Services;

internal static class IranGeographySeed
{
    internal static async Task SeedAsync(SmartDbContext db, CancellationToken ct)
    {
        // Fresh installation seeds countries before calling this helper.
        // Do not insert a duplicate country during an early migration on an empty database.
        var iranCountries = await db.Countries
            .Where(x => x.TwoLetterIsoCode != null && x.TwoLetterIsoCode.Trim().ToUpper() == "IR")
            .OrderBy(x => x.Id)
            .ToListAsync(ct);
        var countryIds = iranCountries.Select(x => x.Id).ToArray();
        var tehranProvinces = await db.StateProvinces
            .Where(x => countryIds.Contains(x.CountryId) &&
                (x.Name.Trim() == "تهران" || x.Name.Trim().ToUpper() == "TEHRAN" || x.Name.Trim().ToUpper() == "TEHRAN PROVINCE" || x.Abbreviation == "IR-23"))
            .OrderByDescending(x => db.Cities.Any(c => c.StateProvinceId == x.Id && (c.Name.Trim() == "تهران" || c.Name.Trim().ToUpper() == "TEHRAN")))
            .ThenBy(x => x.Id)
            .ToListAsync(ct);
        var province = tehranProvinces.FirstOrDefault();
        var iran = province == null
            ? iranCountries.FirstOrDefault()
            : iranCountries.First(x => x.Id == province.CountryId);
        if (iran == null)
        {
            if (!await db.Countries.AnyAsync(ct)) return;
            iran = new Country
            {
                Name = "ایران", TwoLetterIsoCode = "IR", ThreeLetterIsoCode = "IRN", NumericIsoCode = 364,
                Published = true, AllowsBilling = true, AllowsShipping = true, DiallingCode = 98
            };
            db.Countries.Add(iran);
            await db.SaveChangesAsync(ct);
        }

        if (province == null)
        {
            province = new StateProvince { CountryId = iran.Id, Name = "تهران", Published = true };
            db.StateProvinces.Add(province);
            await db.SaveChangesAsync(ct);
        }

        if (!await db.Cities.AnyAsync(x => x.StateProvinceId == province.Id &&
            (x.Name.Trim() == "تهران" || x.Name.Trim().ToUpper() == "TEHRAN"), ct))
        {
            db.Cities.Add(new City { StateProvinceId = province.Id, Name = "تهران", Published = true });
            await db.SaveChangesAsync(ct);
        }
    }
}
