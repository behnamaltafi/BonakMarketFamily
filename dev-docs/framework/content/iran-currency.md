# Iranian currency — phase 1

## Native reuse audit

| Requirement | Native symbol / source | Decision and gap | Verification |
|---|---|---|---|
| Base and exchange currency | Core/Common/Configuration/CurrencySettings.cs; CurrencyService.PrimaryCurrency and PrimaryExchangeCurrency; Admin/CurrencyController.SetPrimaryCurrency | Reuse global settings and admin controls | Persian installation test |
| Customer currency | Core/Platform/Common/DefaultWorkContextSource.ResolveWorkingCurrencyAsync; Store.DefaultCurrencyId | Reuse native published currency and store preference; only IRT is published on new Persian installs | Persian installation test |
| Fixed rate and formatting | Core/Common/Domain/Money.ExchangeTo; Currency.Rate, CustomFormatting, RoundNumDecimals | Reuse native conversion; one fractional toman digit preserves a whole rial | Round-trip assertions |
| Fresh installation | InstallationSeedDescriptors.Currencies and Stores; InstallationDataSeeder.PopulateSettings | Extend fa-IR overlays only; foreign currency rates are not valid against IRR and must not be inherited | Persian installation test and existing all-culture tests |
| Existing installation | Core/Migrations/20261204143000_IranCurrency.cs; IDataSeeder | Guarded, idempotent provisioning of an unpublished IRT only for an explicitly IRR-based installation; no change to monetary data or preferences | Migration tests and manual database verification |

## Existing database rollout

The migration intentionally does not switch an existing base or exchange currency, publish IRT, overwrite a preexisting IRT, or change historical order amounts. If the current base is USD or any other currency, confirm the actual unit of every stored monetary amount and historical order before any switch. Never relabel genuine USD amounts as IRR. Do not rerun the installer on an existing database.

After the remaining storefront, order history, payment and ERP phases are validated, use Configuration > Regional Settings > Currencies to establish IRR (rate 1), IRT (rate 0.1 relative to IRR), disable automatic exchange rates, and set the intended store currency. Review foreign currency rates, customer preferences, store mappings and old order currency snapshots before publishing IRT. Keep IRR as the accounting base. IRT is an internal code, not an ISO 4217 code. Existing IRT records must be checked manually. The display precision is one decimal so a whole rial is not lost.

For new Persian installations the native installer configures IRR as base and IRT as the sole published currency. Sample catalog amounts are illustrative and are not exchange-rate converted.

## Scope and verification

This change is limited to seed configuration and conservative existing-database provisioning. Storefront cart/order responses, OData, payment and ERP amount contracts are not changed in phase 1. Do not deploy the full customer-facing currency switch until those phases are complete. Run the existing installation suite, targeted Iran currency tests, full build and SQL Server integration smoke tests before release. No production database operation is part of this change.
