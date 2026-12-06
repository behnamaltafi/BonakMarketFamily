# Persian (Iran) storefront localization

This branch adds an installable `fa-IR` culture for BonakMarket's current seed format.

## Language policy

Persian (fa-IR) is the default installer language; English (en-US) remains available.
German cultures are excluded from installer discovery, administration language creation/publishing,
and online resource discovery/download. German seed overlays, module locale files and bundled
email templates are removed from source. Existing database languages are intentionally not
deleted by this change: migrate references and back up existing translations before removing
German from an installed store. Existing deployments may retain old App_Data files; remove the
German seed and email directories during deployment after checking for customized templates.

## New installations

Choose **فارسی (ایران)** as the installation language. The `fa-IR` resource catalog, Persian installer labels, RTL text direction and initial core topic translations are loaded by BonakMarket's seed mechanism. The existing Flex theme already provides an RTL stylesheet; its Persian-specific font stack has been enabled without bundling proprietary font files.

## Existing installations

Installation seeds are not automatically re-applied to an existing database. Open **Configuration > Regional Settings > Languages**, add/enable **Persian (Iran)** with culture `fa-IR`, SEO code `fa`, RTL enabled, and flag `ir.png`, and import `src/BonakMarket.Web/App_Data/Seed/cultures/fa-IR/resources/all.smres.xml` as that language's XML resources. Publish/assign the language to the store and make it the preferred/default language in the admin language/store configuration. Restart or clear localization caches if required.

Store-specific content (products, categories, menus, CMS pages, and previously installed sample data) is stored in the database and must be translated using the localized entity editor; the seed overlays only apply on new installations. Do not rerun the installer against an existing database.

## Translation coverage and attribution

The base Persian translations are adapted from [pineportal/PersianSmartstore, 6.4.0.x](https://github.com/pineportal/PersianSmartstore), licensed under AGPL-3.0, matching the parent project. They have been reconciled by resource key with the English resources in this checkout. Text entries missing from the source translation or containing incompatible formatting placeholders fall back to the corresponding English value. SMS/OTP plugin resources remain in `src/BonakMarket.Modules/BonakMarket.MultiSms/Localization/resources.fa-ir.xml` and are unchanged.

For complete localized operation, translate the remaining English fallback keys, all installed module resources, and business content, then test forms, checkout, account and administration screens in RTL.

## Validation

Run `dotnet build BonakMarket.sln -c Release`, then seed tests and UI smoke tests against a disposable SQL Server database. Verify `<html lang="fa" dir="rtl">`, checkout, date/number formatting, OTP messages, and proper isolation of phone/code inputs.

## Phase 1 native reuse audit

| Requirement | Native implementation | Decision | Verification |
|---|---|---|---|
| Default Persian installer | InstallationService, culture installation.xml | Reuse cookie selection and configured default; disable German discovery | InstallationServiceLanguageTests |
| Prevent German reinstallation | LanguageController, XmlResourceManager, CultureHelper | Extend existing creation/edit/download paths with a common culture-family check | Culture-family cases; admin smoke test pending |
| Module and message resources | Module XML importer; MessageTemplateService.ResolveTemplateDirectory | Remove German source packs; retain English fallback and existing database templates | Install and template smoke tests pending |
| Core translations | LocaleResourcesBuilder fluent API; SmartDbContextDataSeeder | Use English fallback and Persian override for new/changed resources; retain historical overload | Migration and translation tests pending |

Remaining work: complete existing core seeder and XML translations, add Persian templates and missing module resources, audit other entry points and existing database language references, migrate installed databases safely, and validate RTL/calendar/formatting. No database deletion is included in phase 1.

## Phase 2 progress

- All ten modules that already provide English XML locale resources now have Persian counterparts.
  Seven new packs contain 217 translated value entries. The existing Identity, MultiSms and
  StorefrontApi packs were checked for key and numeric placeholder parity.
- The active dashboard seeder now uses the native English fallback and Persian override for
  all 67 resource registrations, including the widget count hint.
- The Persian installer help link and module installation progress text are translated.
- A module XML parity test checks resource paths, root-key behavior, RTL and format items.
- The ERP module has no English/Persian resource catalog and still requires an end-to-end UI
  audit. The Core XML catalogs have 7,101 matching resource keys; 275 values are identical
  between languages (some are technical terms or intentional identical strings), and six
  additional different values contain no Persian characters. These counts are candidates
  for review, not a count of confirmed missing translations. Active seeder keys not present
  in the base catalog still need translation. No runtime tests have been executed here.

## Active Core seeder completion

All 303 active `SmartDbContextDataSeeder` resource registrations now provide
a Persian value (including the formerly German-only order total resource).
There are 77 Persian help hints. Existing English source expressions, resource
keys, format placeholders, and historical migrations are preserved. The legacy
EN/DE builder overload remains for compatibility with historical callers.
`CoreSeederLocalizationTests` checks the actual builder entries for Persian
coverage, absence of German entries, and numeric format-item parity.

## Core catalog and ERP completion progress

- 117 additional user-facing values were translated in the Persian Core XML catalog.
  All 7,101 keys still match English and numeric format items match for every key.
  The remaining 164 review candidates (162 identical values and two other non-Persian
  values) include AI prompt fragments, UI labels and technical strings. Review
  executable AI prompt fragments separately from display labels before changing them.
- ERP now has 146 resource keys in each of its English and Persian XML catalogs.
  Its four existing administration views use the native Razor T helper, and existing
  model fields use LocalizedDisplay. The menu uses the native resource key, as does
  StorefrontApi. Existing posted operation values, provider IDs, database schema,
  JSON preview/error contracts and technical error codes are preserved. User-facing
  ERP save and staging errors use localized messages with a fallback containing the
  original code. The provider identifiers and scheduled-task display still need
  runtime review alongside UI/date formatting.

| Requirement | Native reuse | Verification |
|---|---|---|
| Core catalog | Existing all.smres.xml and native XML importer | CoreCatalogLocalizationTests; static key/format-item comparison passed |
| ERP UI | Existing module XML importer, Razor T, LocalizedDisplay and MenuItemBuilder.ResKey | ModuleLocalizationTests; static resource-key and format-item comparison passed; Razor build and UI smoke tests pending |
| ERP contract | Existing controllers, posted form values and error codes | Static comparison; integration tests pending |

Build, SQL Server migration and UI smoke tests have not been executed in this environment.

## Persian typography and RTL

- Vazirmatn v33.003 is self-hosted under `wwwroot/fonts/vazirmatn` with its SIL OFL 1.1 license and pinned upstream source. The unmodified font blobs are verified against upstream Git object IDs. The variable WOFF2 is used for modern browsers and regular/bold TTF faces are available for legacy PDF rendering. No external font CDN is required.
- The existing CommonBundles pipeline exposes one language-scoped style bundle shared by admin, installer, public document and print layouts. It is registered before installation. The existing CSS URL rewriter resolves relative font paths and application path bases.
- The installer now emits both lang and dir and uses the existing admin RTL bundle. English is unchanged; technical input values keep LTR ordering. Existing RTL locale-editor controls are retained. The native left admin sidebar placement is deliberate and remains unchanged because its JavaScript and layout use physical positioning; labels align naturally and the settings navigation uses logical leading-edge radii.

| Requirement | Native reuse | Verification |
|---|---|---|
| Persian font | CommonBundles, CssRewriteUrlProcessor, existing Razor layouts | Source asset/blob parity verified; browser network and PDF rendering checks pending |
| RTL installer | InstallationLanguage.IsRightToLeft and admin-theme-rtl.css | Static markup check; installer smoke test pending |
| RTL admin | Existing admin _rtl.scss, settings navigation, language attributes | RTL/LTR responsive visual check pending |
| Technical values | Existing native input types and explicit dir attributes | OTP, SKU, email and ERP JSON input smoke tests pending |

Do not infer that the native Moment calendar is Persian simply because fa-IR is set. Date editing and display need separate calendar verification; this typography change does not change timestamps or API contracts.

## Native Persian calendar

The server reports the actual `DateTimeFormat.Calendar` through RequestCultureMiddleware. The existing Moment-based picker delegates Persian calendar arithmetic and formatting to a small browser Intl adapter only when that calendar is Persian. It still stores Gregorian Moment values, uses Gregorian day action IDs, and sends localized form text with ASCII digits to the existing culture-aware ASP.NET model binding. No database or JSON converter is changed. The shared globalization formatter, form validation, and date columns in the native grid use the same calendar conversion. Native HTML date inputs and other custom date displays are separate audit targets.

| Requirement | Native reuse | Verification |
|---|---|---|
| Persian date conversion | Intl Persian calendar + existing Moment date values | Leap day, month navigation, format/parse and digit normalization tests |
| Native picker | Existing DateTimePicker lifecycle and editor initialization | Static integration and JS tests; browser interaction smoke test pending |
| Date form binding | Existing request culture and ASP.NET form binding | SQL Server edit/filter roundtrip tests pending; API JSON unchanged |
| Date grid | Existing globalization formatter and datagrid renderCellValue | Format/parse tests; admin grid smoke test pending |

Browsers without Intl Persian calendar support do not initialize a Gregorian picker over Persian values. Calendar editing must be verified with actual persisted values before production deployment.

The native picker now reads its 26 tooltip labels from the existing client resource dictionary (English and Persian entries in the active seeder). The JavaScript regression suite covers Gregorian/Persian conversion, invalid dates, Persian digits, rendered month/day identity, date limits, navigation and English behavior. Run `node --test test/BonakMarket.Web.Tests/Admin/Localization/persian-calendar.tests.cjs`. The test bodies were exercised against the actual repository scripts and bundled Moment in a JavaScript isolate; .NET round-trip tests are included but not run here.

## Persian email templates and regional defaults

The 25 English message template names have matching Persian files in App_Data/EmailTemplates/fa. The native MessageTemplateService resolves fa-IR to fa. Liquid expressions and directives remain unchanged; Persian bodies use an RTL wrapper. Shared Liquid partials and actual mail rendering still require verification. Existing stored templates are not replaced automatically.

Fresh fa-IR installations now seed the Iran country name and prioritize it in country lists, preserving the existing ISO codes, dialing code and billing/shipping eligibility. The existing IranGeographySeed continues to provide Tehran province and city. Other countries remain available. DateTimeSettings.DefaultStoreTimeZoneId is seeded as Asia/Tehran (IANA; .NET resolves it on supported Windows/Linux installations). No existing store settings, tax rules or UTC persistence are changed.

| Requirement | Native reuse | Verification |
|---|---|---|
| Iran country | Countries descriptor and culture overlay; existing IranGeographySeed | PersianRegionalSeedTests; SQL Server installation pending |
| Tehran time zone | DateTimeSettings and DateTimeHelper | PersianRegionalSeedTests; runtime time zone and UI checks pending |
| Persian emails | MessageTemplateService culture fallback and existing Liquid templates | Static Liquid token parity; render/send tests pending |

Metric units and currency are separate tasks: changing the base measure requires rebasing all conversion ratios, and changing the base currency must not reinterpret existing monetary values.

## Metric measures

Fresh Persian installations use cm and kg as base measures through MeasureSettings and the native seed overlays. All existing measure ratios are rebased to the selected unit, preserving stable system keywords. Liter and milliliter retain the existing approximate weight-equivalence convention (water density); they are not general mass conversions. The sample catalog overlays convert the existing pound-denominated product weights, variant adjustments and combination overrides to kg, rounded to four decimals. English installations retain their original settings. Existing database values are not converted automatically.

Native reuse: MeasureService, MeasureSettings, installation seed descriptors and culture overlays. PersianMeasureSeedTests exercises seeded settings, actual conversion service and sample weights; SQL Server and UI tests are pending.

## Iranian default currency

Fresh fa-IR installations use IRR as the sole seeded currency, with rate 1, fa-IR display locale and zero decimal places. Both global currency settings and store currency references point to IRR. Automatic exchange updates are disabled; the existing foreign currency records and their USD-based rates are not seeded for Persian installations. English installations keep their original currency configuration. Other currencies may be configured explicitly by an administrator with valid rates relative to IRR. The sample catalog remains illustrative: its numeric price values are not exchange-converted and must not be used as production prices.

The existing Money.TruncatedAmount calculation divided by DecimalDigits, which caused a divide-by-zero for zero-decimal currencies. It now uses the native decimal.Round overload with MidpointRounding.ToZero. Native formatting is retained rather than using a custom currency format that would override HideCurrency. Storefront pricing already uses the native price currency code and amount; Varanegar staging reads source prices without currency conversion, so the upstream denomination must be verified before importing real prices. No API contracts or ERP mappings are changed. Toman display or conversion is not enabled by default. Existing databases are not modified.

| Requirement | Native reuse | Verification |
|---|---|---|
| IRR default | Currency descriptor, CurrencySettings, Store currency references, culture overlays | PersianCurrencySeedTests; execution pending |
| Zero decimal places | Money and existing Currency rounding configuration | Truncation regression tests; execution pending |
| Exchange safety | CurrencyService, UpdateExchangeRateTask | No stale USD-based rates seeded; provider and checkout runtime verification pending |


## Existing database upgrade

The PersianLocalizationMigration is a late native FluentMigrator data migration. It skips an empty store database, validates the deployed Persian resource files before creating a language, imports core and installed module resources using XmlResourceManager with updateTouchedResources=false, and publishes unrestricted fa-IR only after resource import. It preserves English, unpublishes German without deleting its ID or historical resources, sets Persian as the first language and updates global and existing store-specific default admin language settings. Existing explicit per-user preferences are not rewritten. The migration is repeatable and does not modify prices, currency IDs, measures, orders, customer addresses or business settings. The regression test exercises two passes and preserves touched resources and product values. Tests must be run before deployment.

### Production rollout (SQL Server)

1. Take a verified full database backup and backup App_Data; rehearse on a restored database. Deploy the published application including App_Data/Seed/cultures/fa-IR/resources and module Localization files. Do not overwrite tenant-specific configuration or rerun the installer.
2. Start the application to apply migrations. Check migration history and startup logs; verify Persian admin access, English fallback and German unpublished. Restart to refresh cached language/settings if necessary.
3. In the existing admin language settings, verify any store or customer-specific language selections. Review customized resource entries (touched entries are intentionally retained).
4. Review each email template and preserve customized subjects, bodies, recipients, accounts, attachments and store mappings. The native bulk import overwrites existing text; do not invoke it blindly. Apply the Persian subject/body as a language-specific value in admin after backup, or explicitly approve a replacement for an unmodified template. Test mail rendering and sending. Existing templates are intentionally not overwritten by the migration.
5. Review the existing time zone in DateTimeSettings and change it to Asia/Tehran only after checking scheduled jobs and reporting. Existing configurations are retained automatically.
6. Inspect the current primary and exchange currency, store currency references, ERP source denomination, products, discounts, orders and integrations. Do not relabel an existing USD or toman amount as IRR. If existing amounts already represent rial, plan a separately approved metadata correction; otherwise use a separately approved monetary conversion with accounting reconciliation. Do not use seeded exchange rates.
7. Inspect current base dimensions/weights and stored product, variant, shipping and integration values. Changing base units without converting the values and rebasing ratios is unsafe. Use a separately reviewed conversion plan if required. Never automatically change existing measurements based only on the old unit IDs.
8. Verify catalog, checkout, reports, existing orders and emails on staging; promote only after acceptance. Rollback uses the verified backup and previous application package, not a destructive Down migration.

Native reuse: FluentMigrator/IDataSeeder, XmlResourceManager, IModuleCatalog and Language/Setting entities. No schema changes. Migration and SQL Server staging execution pending.

## Migration safety audit

The upgrade reuses native SeedDataSource culture metadata, XmlResourceManager, CultureHelper and DbContextScope. It checks culture and SEO code collisions, duplicate scoped admin settings and existing case-insensitive Persian resource keys before importing. A neutral fa language is reused and normalized to fa-IR without changing its ID. Ambiguous pre-existing language/resource/setting duplicates cause a clear error instead of deleting historical rows. The late data seeder wraps all database changes in a serializable transaction; run deployment with a single migrating application instance. The native late migration queue is process-local, so if a late seeder fails after the migration history is recorded, restore the pre-upgrade backup and retry the deployment after resolving the cause; do not assume restarting retries it. IranGeographySeed reuses an existing Tehran province and city even when historical duplicate Iran countries exist, without deleting or remapping them. Fresh language seeding sets RTL using the native culture. Regression tests cover neutral culture reuse, stable resource counts, retained touched resources and duplicate geography. Full build and SQL Server tests are not yet executed.

### Read-only SQL Server duplicate preflight

Run on a restored staging database before deployment, and again after deployment. These queries do not change any data. Existing duplicates are not silently deleted. Investigate any returned rows and their references before remediation.

```sql
SELECT LOWER(LTRIM(RTRIM(LanguageCulture))) AS Culture, COUNT(*) AS Total
FROM [Language]
GROUP BY LOWER(LTRIM(RTRIM(LanguageCulture)))
HAVING COUNT(*) > 1;

SELECT LOWER(UniqueSeoCode) AS SeoCode, COUNT(*) AS Total
FROM [Language]
WHERE NULLIF(UniqueSeoCode, '') IS NOT NULL
GROUP BY LOWER(UniqueSeoCode)
HAVING COUNT(*) > 1;

SELECT LanguageId, LOWER(ResourceName) AS ResourceKey, COUNT(*) AS Total
FROM LocaleStringResource
GROUP BY LanguageId, LOWER(ResourceName)
HAVING COUNT(*) > 1;

SELECT StoreId, LOWER(Name) AS SettingName, COUNT(*) AS Total
FROM Setting
GROUP BY StoreId, LOWER(Name)
HAVING COUNT(*) > 1;

SELECT TwoLetterIsoCode, COUNT(*) AS Total
FROM Country
WHERE NULLIF(TwoLetterIsoCode, '') IS NOT NULL
GROUP BY TwoLetterIsoCode
HAVING COUNT(*) > 1;

SELECT CountryId, LOWER(Name) AS ProvinceName, COUNT(*) AS Total
FROM StateProvince
GROUP BY CountryId, LOWER(Name)
HAVING COUNT(*) > 1;

SELECT StateProvinceId, LOWER(Name) AS CityName, COUNT(*) AS Total
FROM City
GROUP BY StateProvinceId, LOWER(Name)
HAVING COUNT(*) > 1;

SELECT CurrencyCode, COUNT(*) AS Total
FROM Currency
GROUP BY CurrencyCode
HAVING COUNT(*) > 1;

SELECT SystemKeyword, COUNT(*) AS Total
FROM MeasureWeight
GROUP BY SystemKeyword
HAVING COUNT(*) > 1;

SELECT SystemKeyword, COUNT(*) AS Total
FROM MeasureDimension
GROUP BY SystemKeyword
HAVING COUNT(*) > 1;
```

Static branch audit: English/Persian core packs have 7,101 matching resource keys each, with no case-insensitive duplicates. All eleven active module Persian XML packs have no duplicate scoped keys. The 25 Persian email template files are present. Shared Liquid partials already use the native T filter for labels and Context.LanguageRtl for direction, so no additional partials are required. The old src/Smartstore.Web/Modules build tree still contains legacy German files; it was not changed by this branch. Confirm it is not deployed. The database regression tests now include absent/neutral Persian, ambiguous existing languages, repeated imports, and rollback after a simulated module catalog error. No live SQL Server data was accessed.

Native global resource migration also runs before the late upgrade. Its lookup now falls back to a case-insensitive resource-key match on case-sensitive database collations and uses case-insensitive culture matching, without duplicating existing resource rows or changing the normal indexed exact lookup. LocaleResourcesMigrationTests covers that path twice. Geography checks normalize country codes and Tehran name casing; existing IDs are preserved. Persian upgrade rejects malformed whitespace-padded resource keys before importing. Static placeholder parity: all 7,101 English/Persian core entries preserve their numeric formatting placeholders. Six existing Persian calendar regression cases passed in a V8 isolate using the checked-in source and a minimal Node assertion/test adapter; real browser and .NET tests remain pending.
