# Persian catalog text normalization

## Native reuse audit

| Requirement | Native source | Decision | Verification |
| --- | --- | --- | --- |
| Canonical display text | src/BonakMarket/Extensions/StringExtensions.Manipulation.cs | Extend existing StringExtensions; keep presentation-only digit formatting and broad diacritic removal separate. | PersianTextNormalizationTests |
| Save product, category and brand names | ProductHook, CategoryHook, ManufacturerHook | Extend native Important hooks, only added or modified name properties. | Relational hook tests still required. |
| Attribute names and tags | ProductVariantAttributeValueHook, ProductTagService, DbSaveHook | Extend existing hooks/service and add typed hooks where there is no name hook. | Attribute and tag integration tests still required. |
| Persian localized names | LocalizedPropertyAuditHook, ILanguageService | Add scoped native hook with catalog-name and Persian-culture allowlist; keep audit separate. | Language isolation tests still required. |
| Import name matching | ProductImporter, CategoryImporter, ManufacturerImporter | Normalize name keys before matching canonical records; do not normalize identifiers. | Import tests still required. |
| Storefront search | CatalogText, ProductCatalogQueries, CatalogQueries | Extend existing relational expressions using the same replacement table; keep paging, scope and search modes. | PersianTextNormalizationTests; SQL Server translation and provider integration still required. |
| ERP draft products | ErpDraftProductService | Existing tracked Product save goes through ProductHook; preserve raw staged data and SKU. | ERP integration test still required. |

The storage policy preserves ZWNJ and meaningful marks, maps common Arabic letters and localized digits, and normalizes Arabic presentation forms only. Search folds spaces, half spaces, basic vowel marks and canonical character variants. SQL replacement expressions do not perform Unicode FormKC, so historical presentation forms must already be canonicalized in the database. Existing SKU, barcodes, URLs, HTML and database schema are not modified.

The existing native indexed/MVC/admin and arbitrary OData query paths, direct SQL and bulk operations that bypass tracked saves have not been comprehensively verified. No migration or backfill is included. Check query execution plans and run the real SQL Server provider tests before merging.
