using System.Globalization;
using System.Xml;
using FluentMigrator;
using BonakMarket.Caching;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Data.Migrations;
using BonakMarket.Core.Localization;
using BonakMarket.Data.Migrations;
using BonakMarket.Engine.Modularity;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-01 08:00:00", "Core: Persian localization upgrade")]
internal sealed class PersianLocalizationMigration(IApplicationContext appContext, IModuleCatalog moduleCatalog)
    : Migration, IDataSeeder<SmartDbContext>
{
    public DataSeederStage Stage => DataSeederStage.Late;
    public bool AbortOnFailure => true;

    public override void Up()
    {
    }

    public override void Down()
    {
        // Retain language IDs, historical translations and user data.
    }

    public async Task SeedAsync(SmartDbContext context, CancellationToken cancelToken = default)
    {
        if (!await context.Stores.AnyAsync(cancelToken))
        {
            return;
        }

        var directory = appContext.AppDataRoot.GetDirectory("Seed/cultures/fa-IR/resources");
        var files = directory.Exists ? directory.EnumerateFiles("*.smres.xml").ToArray() : [];
        if (files.Length == 0)
        {
            throw new InvalidOperationException("Persian locale resources are missing from the deployment.");
        }

        var manager = new XmlResourceManager(context, NullRequestCache.Instance, NullCache.Instance,
            null, null, NullLogger.Instance, null, null, appContext, null);
        var documents = files.Select(file =>
        {
            var document = new XmlDocument();
            document.Load(file.PhysicalPath);
            return manager.FlattenResourceFile(document);
        }).ToArray();

        var languages = await context.Languages.ToListAsync(cancelToken);
        var persian = languages.FirstOrDefault(x => string.Equals(x.LanguageCulture, "fa-IR", StringComparison.OrdinalIgnoreCase));
        if (persian == null)
        {
            persian = new Language
            {
                Name = "فارسی (ایران)",
                LanguageCulture = "fa-IR",
                UniqueSeoCode = "fa",
                FlagImageFileName = "ir.png",
                Rtl = true,
                Published = false
            };
            context.Languages.Add(persian);
            await context.SaveChangesAsync(cancelToken);
            languages.Add(persian);
        }

        foreach (var document in documents)
        {
            cancelToken.ThrowIfCancellationRequested();
            await manager.ImportResourcesFromXmlAsync(persian, document, updateTouchedResources: false);
        }

        foreach (var module in moduleCatalog.GetInstalledModules())
        {
            cancelToken.ThrowIfCancellationRequested();
            await manager.ImportModuleResourcesFromXmlAsync(module, null, false, [persian]);
        }

        persian.Rtl = true;
        persian.Published = true;
        persian.LimitedToStores = false;
        persian.DisplayOrder = 0;

        foreach (var language in languages.Where(x => x.Id != persian.Id))
        {
            if (language.LanguageCulture.Equals("de", StringComparison.OrdinalIgnoreCase)
                || language.LanguageCulture.StartsWith("de-", StringComparison.OrdinalIgnoreCase))
            {
                language.Published = false;
            }

            if (language.DisplayOrder <= 0)
            {
                language.DisplayOrder = 1;
            }
        }

        var settings = await context.Settings
            .Where(x => x.Name.ToLower() == "localizationsettings.defaultadminlanguageid")
            .ToListAsync(cancelToken);
        var languageId = persian.Id.ToString(CultureInfo.InvariantCulture);
        if (!settings.Any(x => x.StoreId == 0))
        {
            context.Settings.Add(new Setting
            {
                Name = "localizationsettings.defaultadminlanguageid",
                Value = languageId,
                StoreId = 0
            });
        }

        foreach (var setting in settings)
        {
            setting.Value = languageId;
        }

        await context.SaveChangesAsync(cancelToken);
    }
}
