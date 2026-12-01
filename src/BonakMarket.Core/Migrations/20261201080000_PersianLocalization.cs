using System.Data;
using System.Globalization;
using System.Xml;
using FluentMigrator;
using BonakMarket.Caching;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Data.Migrations;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Installation.Seeding;
using BonakMarket.Data;
using BonakMarket.IO;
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

        var seedRoot = new LocalFileSystem(PathUtility.Join(appContext.AppDataRoot.Root, SeedDataSource.AppDataFolder));
        var metadata = SeedDataSource.DiscoverCultures(seedRoot)
            .Single(x => x.Culture.Equals("fa-IR", StringComparison.OrdinalIgnoreCase));
        var directory = seedRoot.GetDirectory(PathUtility.Join(SeedDataSource.CulturesFolder, metadata.Culture, SeedDataSource.ResourcesFolder));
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

        using var scope = new DbContextScope(context, autoDetectChanges: true);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancelToken);

        var languages = await context.Languages.OrderBy(x => x.Id).ToListAsync(cancelToken);
        var candidates = languages.Where(x =>
            string.Equals(x.LanguageCulture?.Trim(), metadata.Culture, StringComparison.OrdinalIgnoreCase)
            || string.Equals(x.LanguageCulture?.Trim(), "fa", StringComparison.OrdinalIgnoreCase)).ToList();

        if (candidates.Count > 1)
        {
            throw new InvalidOperationException("Multiple Persian language records exist. Resolve the duplicate language IDs before migrating.");
        }

        var persian = candidates.SingleOrDefault();
        if (languages.Any(x => x.Id != persian?.Id && string.Equals(x.UniqueSeoCode?.Trim(), metadata.UniqueSeoCode, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("The Persian SEO code is already assigned to another language.");
        }

        var settings = await context.Settings
            .Where(x => x.Name.Trim().ToLower() == "localizationsettings.defaultadminlanguageid")
            .ToListAsync(cancelToken);

        if (settings.GroupBy(x => x.StoreId).Any(x => x.Count() > 1))
        {
            throw new InvalidOperationException("Duplicate default admin language settings exist for a store.");
        }

        if (persian != null)
        {
            var keys = await context.LocaleStringResources
                .Where(x => x.LanguageId == persian.Id)
                .Select(x => x.ResourceName)
                .ToListAsync(cancelToken);

            if (keys.Any(x => x != x.Trim()) || keys.GroupBy(x => x.Trim(), StringComparer.OrdinalIgnoreCase).Any(x => x.Count() > 1))
            {
                throw new InvalidOperationException("Duplicate or malformed Persian resource keys exist. Resolve them before migrating.");
            }
        }
        if (persian == null)
        {
            persian = new Language
            {
                Name = metadata.Name,
                LanguageCulture = metadata.Culture,
                UniqueSeoCode = metadata.UniqueSeoCode,
                FlagImageFileName = metadata.FlagImageFileName,
                Rtl = true,
                Published = false
            };
            context.Languages.Add(persian);
            await context.SaveChangesAsync(cancelToken);
            languages.Add(persian);
        }

        persian.LanguageCulture = metadata.Culture;
        persian.UniqueSeoCode = metadata.UniqueSeoCode;
        await context.SaveChangesAsync(cancelToken);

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
            if (CultureHelper.IsGermanCulture(language.LanguageCulture))
            {
                language.Published = false;
            }

            if (language.DisplayOrder <= 0)
            {
                language.DisplayOrder = 1;
            }
        }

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
            setting.Name = "localizationsettings.defaultadminlanguageid";
            setting.Value = languageId;
        }

        await context.SaveChangesAsync(cancelToken);
        await transaction.CommitAsync(cancelToken);
    }
}
