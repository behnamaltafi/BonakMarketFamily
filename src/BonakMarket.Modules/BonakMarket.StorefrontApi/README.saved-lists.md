# Customer saved lists — phase 1

Status: implemented on the phase branch after explicit approval of the Core and schema changes. Build, test execution and database migration execution remain pending.

## Ownership and scope

The named shopping-list capability belongs to Core/Checkout/ShoppingLists. ShoppingListService owns list lifecycle, validation, customer/store isolation and persistence. StorefrontApi provides request authorization, DTOs, paging, current catalog projection and native cart orchestration. Core has no StorefrontApi dependency.

The existing single Wishlist, shopping cart, checkout, orders, sharing, ERP integration and MVC behavior are not replaced or changed. No automatic migration of existing Wishlist items is performed. A saved list is a persistent shopping plan, not a reservation, price source or order.

## Native reuse audit

| Requirement | Native source (under src/) | Decision | Verification |
| --- | --- | --- | --- |
| Named list lifecycle | BonakMarket.Core/Checkout/Cart/Domain/ShoppingCartType.cs; Core/Common/Domain/CollectionGroup.cs; Core/Common/Services/CollectionGroupService.cs | Core extension. Native Wishlist is one cart type; CollectionGroup is global classification, not a private shopping list. Generic attributes are not a relational list aggregate. | ShoppingListSqlServerTests: independent lists, rename/delete, counts, uniqueness. |
| Existing wishlist | BonakMarket.Modules/BonakMarket.StorefrontApi/Controllers/WishlistController.cs; BonakMarket.Web/Controllers/ShoppingCartController.cs; Core/Checkout/Cart/Domain/ShoppingCartItem.cs | Reuse unchanged. No writes to native wishlist from named-list operations. | SavedListContractTests and existing CartStateContractTests. |
| Catalog and prices | StorefrontApi/Security/StorefrontScope.cs; Services/ProductCatalogMapper.cs; Core/Catalog/Products/Extensions/ProductQueryExtensions.cs; Core/Platform/Security/Services/IAclService.cs; Core/Platform/Stores/Services/IStoreMappingService.cs | Reuse native visibility, store/role mappings and price projection. Store references and desired quantities only. | SQL tests and native catalog/price permission integration before merge. |
| Selection validation | StorefrontApi/Models/AddCartItem.cs; Models/VariantChoice.cs; Services/ProductSelection.cs; Core/Catalog/Attributes/Domain/ProductVariantAttribute.cs | Reuse the native attribute/value relationship and list/multiple-choice rules for saved selections; native cart validates actual purchase at copy time. Do not accept client raw attributes. | ShoppingListSelectionTests, ShoppingListSqlServerTests. |
| Copy to cart | StorefrontApi/Services/CartFacade.cs (AddAsync); Core/Checkout/Cart/Services/IShoppingCartService.cs (AddToCartAsync) | Native cart add, not TransferAsync, so named list never moves/deletes. Copy all is sequential and stops on first rejection. No duplicated price, required-product or stock logic. | SavedListContractTests; native cart integration still required. |
| Authorization and paging | StorefrontApi/Controllers/StorefrontController.cs; Security/StorefrontRequestContext.cs; Queries/NativePaging.cs; Core/Platform/Security/Services/IPermissionService.cs; native ToPagedList | Use verified customer and current store; both Wishlist permissions required, both Cart permissions for copy, Catalog permission for adding items and product projections. Core enforces registered/active customer, native permission, ownership and bounded pagination. | ShoppingListAccessTests, ShoppingListSqlServerTests, SavedListContractTests, SwaggerContractTests. |
| Persistence | Core/Checkout/SmartDbContext.ShoppingLists.cs; Core/Checkout/Bootstrapping/CheckoutStarter.cs; Core/Migrations/20261212200000_ShoppingLists.cs | Approved Core-owned relational extension using FluentMigrator. Two tables, unique composite indexes, FK cascade from customer/store to list and from list to item. | SQL model tests; migration upgrade and concurrency integration before release. |

All verification listed above is planned or implemented as test code, not claimed executed.

## Persistence and behavior

- ShoppingList: Id, CustomerId, StoreId, Name, NameKey, CreatedOnUtc, UpdatedOnUtc.
- ShoppingListItem: Id, ShoppingListId, ProductId, Quantity, VariantSelection, SelectionKey, CreatedOnUtc, UpdatedOnUtc.
- Name is trimmed, limited to 100 characters and unique within customer/store under Unicode compatibility normalization and invariant case folding. NameKey and SelectionKey are fixed-width SHA-256 fingerprints of canonical data, avoiding provider-specific text collation for uniqueness.
- A canonical selection is sorted numeric attribute/value identifiers. An identical selection in the same list sets quantity rather than incrementing it. Distinct variants of a product can be independent lines.
- Maximum 50 lists per customer/store, 200 distinct selections per list, quantity 1–1000, and 30 variant choices. Lists and item pages use the existing 1-based page/pageSize contract. Serializable writes protect cardinality checks, with unique indexes as database enforcement. Concurrent conflicts return 409 when recognized; after a database/transport error, reload before retry.
- Physical customer/store deletion cascades to lists and items. A soft-deleted customer cannot access the retained lists. Product deletion does not delete list items: they remain removable owned references without catalog metadata.
- No price or availability is stored. Current product data uses the existing native catalog mapper and price permission. A missing, hidden or inaccessible product is represented by a null product field. Catalog prices are indicative at pricingQuantity, not guaranteed prices for the saved desired quantity or variant. Use the existing product quote or native cart state for selected-quantity pricing.

## Additive endpoints

Prefix: /api/storefront/v1/saved-lists. Use customer Bearer authentication. Existing /wishlist and /cart routes are unchanged.

| Method | Path | Successful response |
| --- | --- | --- |
| GET | /?page=1&pageSize=20 | 200 PageDto<SavedListSummaryDto> |
| POST | / | 201 SavedListSummaryDto |
| GET | /{listId}?page=1&pageSize=20 | 200 SavedListDetailDto |
| PUT | /{listId} | 200 SavedListSummaryDto |
| DELETE | /{listId} | 204 |
| POST | /{listId}/items | 200 SavedListItemDto (sets quantity) |
| PUT | /{listId}/items/{itemId} | 200 SavedListItemDto |
| DELETE | /{listId}/items/{itemId} | 204 |
| POST | /{listId}/items/{itemId}/cart | 200 CartStateDto |
| POST | /{listId}/cart | 200 SavedListCopyResultDto |

Create/rename: `{"name":"Weekly purchase"}`.

Set selection: `{"productId":37,"quantity":2,"variants":[]}`. For selected variants, pass `{"variantAttributeId":4,"valueId":8}` objects in variants. Use the actual IDs from the catalog. Quantity update: `{"quantity":3}`. The saved item ID is distinct from product ID and native cart line ID.

Copy operations take no request body. They do not remove the saved list or its selections. Copy one uses native cart success/error semantics. Copy all returns status empty/completed/partial/rejected, and a per-selection outcome added/rejected/not_attempted. After the first native rejection no further cart writes or potentially stale tracked-cart read are performed. The prior successful additions remain; on rejection cart is null and reloadCartRequired is true. Fetch GET /api/storefront/v1/cart. Do not automatically replay copy requests after a rejection, timeout or lost response; native AddAsync is incremental and not idempotent. Inspect the cart first.

## Rollout and review

- Build the solution and publish both BonakMarket.Core and BonakMarket.StorefrontApi with their dependencies, following normal deployment procedure.
- Back up the database and apply the new FluentMigrator migration through the normal native migration process in a test environment before production. It is not executed by this work.
- Run ShoppingListSelectionTests, ShoppingListAccessTests, SavedListContractTests, SwaggerContractTests and existing cart/wishlist tests. To opt in to ShoppingListSqlServerTests, set BONAK_SHOPPING_LIST_TEST_SQLSERVER to an isolated local SQL Server connection. It creates and drops only a generated test database; it verifies the EF model, not the upgrade migration.
- Before merge, verify SQL Server upgrade and concurrent inserts, real native cart integration (including quantity and required products), partial copy recovery, catalog ACL and price permission, and existing checkout regressions.
- Each commit was reviewed for ownership, dependency direction, native reuse, approved scope, existing API compatibility and changed paths. Line endings were normalized to CRLF in the edited files; local git ls-files --eol, compilation, tests and actual deployment were not executed through the connector.

## Phase 4A — per-list notification preferences

GET and PUT /api/storefront/v1/saved-lists/{listId}/notifications return
`{"backInStock":false,"priceDrop":false,"discount":false}` by default.
PUT requires all three explicit boolean values. Replaying the same values does not
change UpdatedOnUtc. Ownership, current store, permissions and serializable writes
reuse ShoppingListService. The existing list DTOs and wishlist APIs are unchanged.

The additive FluentMigrator migration adds three opt-in columns to ShoppingList;
existing records default to false. No new notification channel, subscription table,
price calculator or stock logic is introduced. Test source covers validation,
routing, ownership, store isolation and idempotent replacement.

**Release boundary:** this commit persists preferences only. It does not generate
alerts. Keep the feature unadvertised until native in-app notification delivery,
per-customer/store pricing and observation/deduplication are implemented and
verified. Native BackInStockSubscription is a product-level email subscription,
not a list-level in-app subscription; do not silently create email subscriptions.
CustomerNotification currently requires an order relation, so extending it safely
requires preserving order deduplication and ownership while adding list subjects.
Do not use raw Product.Price as the personalized price source. Build, tests and
migration execution remain pending by request.
