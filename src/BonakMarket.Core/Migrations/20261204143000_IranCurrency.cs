using FluentMigrator;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Common;
using BonakMarket.Core.Data;
using BonakMarket.Core.Data.Migrations;
using BonakMarket.Data.Migrations;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-04 14:30:00", "Core: Iran currency")]
internal sealed class IranCurrencyMigration : Migration, IDataSeeder<SmartDbContext>
{
    public DataSeederStage Stage => DataSeederStage.Early;
    public bool AbortOnFailure => true;

    public override void Up()
    {
        // No schema changes are required.
    }

    public async Task SeedAsync(SmartDbContext context, CancellationToken cancelToken = default)
    {
        // Only provision a display currency when the existing base and exchange
        // currencies are already explicitly configured as IRR. Never reinterpret
        // existing prices or historical orders, or override store preferences.
        var rial = await context.Currencies.AsNoTracking()
            .Where(x => x.CurrencyCode == "IRR")
            .ToListAsync(cancelToken);
        if (rial.Count != 1 || rial[0].Rate != 1m)
        {
            return;
        }

        var settings = await context.Settings.AsNoTracking()
            .Where(x => x.Name.ToLower() == "currencysettings.primarycurrencyid"
                || x.Name.ToLower() == "currencysettings.primaryexchangecurrencyid")
            .ToListAsync(cancelToken);

        var primary = settings.Where(x => x.StoreId == 0
            && string.Equals(x.Name, "CurrencySettings.PrimaryCurrencyId", StringComparison.OrdinalIgnoreCase)).ToList();
        var exchange = settings.Where(x => x.StoreId == 0
            && string.Equals(x.Name, "CurrencySettings.PrimaryExchangeCurrencyId", StringComparison.OrdinalIgnoreCase)).ToList();

        if (primary.Count != 1 || exchange.Count != 1
            || settings.Any(x => x.StoreId != 0)
            || !int.TryParse(primary[0].Value, out var primaryId)
            || !int.TryParse(exchange[0].Value, out var exchangeId)
            || primaryId != rial[0].Id || exchangeId != rial[0].Id)
        {
            return;
        }

        if (await context.Currencies.AnyAsync(x => x.CurrencyCode == "IRT", cancelToken))
        {
            return;
        }

        context.Currencies.Add(new Currency
        {
            Name = "تومان",
            CurrencyCode = "IRT",
            Rate = 0.1m,
            DisplayLocale = "fa-IR",
            CustomFormatting = "#,##0.# 'تومان'",
            RoundNumDecimals = 1,
            Published = false,
            DisplayOrder = 1,
            CreatedOnUtc = DateTime.UtcNow,
            UpdatedOnUtc = DateTime.UtcNow
        });

        await context.SaveChangesAsync(cancelToken);
    }

    public override void Down()
    {
        // Preserve currencies and all historical monetary references.
    }
}
