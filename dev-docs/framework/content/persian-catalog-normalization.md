# Persian catalog text normalization

## Native reuse audit

| Requirement | Native source | Decision | Verification |
| --- | --- | --- | --- |
| Canonical display text | src/BonakMarket/Extensions/StringExtensions.Manipulation.cs | Extend existing StringExtensions; keep presentation-only digit formatting and broad diacritic removal separate. | PersianTextNormalizationTests |
| Save product, category and brand names | ProductHook, CategoryHook, ManufacturerHook | Extend native Important hooks, only added or modified name properties. | PersianCatalogHookTests; relational hook tests still required. |
| Attribute names and tags | ProductVariantAttributeValueHook, ProductTagService, DbSaveHook | Extend existing hooks/service and add typed hooks where there is no name hook. | PersianCatalogHookTests; attribute and tag integration tests still required. |
| Persian localized names | LocalizedPropertyAuditHook, ILanguageService | Add scoped native hook with catalog-name and Persian-culture allowlist; keep audit separate. | PersianCatalogHookTests; full localization integration tests still required. |
| Import name matching | ProductImporter, CategoryImporter, ManufacturerImporter | Normalize name keys before matching canonical records; do not normalize identifiers. | Import tests still required. |
| Storefront search | CatalogText, ProductCatalogQueries, CatalogQueries | Extend existing relational expressions using the same replacement table; keep paging, scope and search modes. | PersianTextNormalizationTests; SQL Server translation and provider integration still required. |
| ERP draft products | ErpCatalogService, ErpDraftProductService | Canonicalize staged display names; preserve raw SnapshotJson and identifiers. Existing tracked draft saves go through ProductHook. | ERP integration test still required. |
| Admin and native LINQ search | TermSearchProduct, RuleQueryableExtensions, CategoryController, ManufacturerController | Reuse native filter descriptors and DSL for simple Persian terms; normalize selectors, not SKU identifiers. | LinqCatalogSearchServiceTests, HomeCatalogSqlServerTests |
| OData mutations | ProductsController, CategoriesController, ManufacturersController | Reuse existing tracked SaveChanges and SEO lifecycle. Standard OData arbitrary filter syntax is unchanged. | API integration tests still required. |

The storage policy preserves ZWNJ and meaningful marks, maps common Arabic letters and localized digits, and normalizes Arabic presentation forms only. Search folds spaces, half spaces, basic vowel marks and canonical character variants. SQL replacement expressions do not perform Unicode FormKC, so historical presentation forms must already be canonicalized in the database. Existing SKU, barcodes, URLs, HTML and database schema are not modified.

The optional external indexed search provider is not included in this repository; its analyzers and arbitrary OData filter semantics are not changed. Direct SQL and bulk operations bypass tracked saves and must normalize their inputs explicitly. Import key normalization is not a new uniqueness constraint: existing collisions and repeated names within a not-yet-committed import batch require explicit source reconciliation. No migration or backfill is included.

Tests were added but not executed: this editing environment has no .NET SDK or SQL Server connection. Check compilation, relational SQL translation, real provider execution plans, hooks, localization and import integration before merging. No API DTO, identifier, existing URL record, or schema is intentionally changed.
