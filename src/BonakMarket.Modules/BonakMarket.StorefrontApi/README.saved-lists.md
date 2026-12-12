# Customer saved lists — phase 1

Status: native reuse audit and design reviewed; implementation is gated on explicit approval of the Core-owned schema extension. No runtime contract or database changes are included in this commit.

## Scope

Support the Bonak Figma saved-list screens (section 608:23630): customers can create, rename and delete named lists, view their item counts and details, add or remove a product, and copy a selected item into their shopping cart. A saved list is a persistent shopping plan, not a second cart, stock reservation, order, or price source.

Domain ownership: place ShoppingList, ShoppingListItem, IShoppingListService and ShoppingListService in BonakMarket.Core/Checkout/ShoppingLists; keep DTOs, verified request scope and HTTP orchestration in StorefrontApi. Core must not depend on StorefrontApi. Reuse native cart operations through Core services, or the existing CartFacade at the API boundary for transport-specific cart handling. Do not add a Core dependency on CartFacade.

Keep the existing /api/storefront/v1/wishlist endpoints, default Wishlist behavior, cart state, checkout, admin MVC, and sharing unchanged. Do not migrate old wishlist entries implicitly. Named lists are private to the verified customer and current store.

## Native reuse audit

| Requirement | Native source (under src/) | Decision and reason | Verification |
| --- | --- | --- | --- |
| Named list lifecycle and counts | BonakMarket.Core/Checkout/Cart/Domain/ShoppingCartType.cs; BonakMarket.Core/Common/Domain/CollectionGroup.cs; BonakMarket.Core/Common/Services/CollectionGroupService.cs; BonakMarket.Web/Areas/Admin/Controllers/CollectionGroupController.cs | Extend via Core-owned shopping-list state. Native Wishlist is one cart type per customer/store; CollectionGroup is global entity classification managed through configuration permissions, not a private shopping list. GenericAttributeService is attribute storage, not a relational list aggregate. Do not repurpose these models or create synthetic customers. | Multiple independent lists, empty lists, rename/delete isolation, counts, uniqueness and concurrency. |
| Existing wishlist | BonakMarket.Modules/BonakMarket.StorefrontApi/Controllers/WishlistController.cs; BonakMarket.Web/Controllers/ShoppingCartController.cs (Wishlist); BonakMarket.Web/Areas/Admin/Controllers/ShoppingCartController.cs (CurrentWishlists); BonakMarket.Core/Checkout/Cart/Domain/ShoppingCartItem.cs | Reuse existing behavior without edits. Named lists must not alter native item quantity, sharing, guest merging, or wishlist-to-cart semantics. | Existing CartStateContractTests and native ShoppingCartServiceTests remain unchanged and pass. |
| Catalog and prices | BonakMarket.Modules/BonakMarket.StorefrontApi/Security/StorefrontScope.cs (Products); Services/CatalogFacade.cs; Services/ProductCatalogMapper.cs | Reuse scoped visibility and native price projection. Store references and customer-selected quantity only, never snapshot price or duplicate pricing logic. | Hidden, deleted, store-restricted and ACL-restricted products expose no metadata; price permission applies; removed products can be removed from an owned list. |
| Selection validation | BonakMarket.Modules/BonakMarket.StorefrontApi/Services/ProductSelection.cs; Models/AddCartItem.cs; Models/VariantChoice.cs | Reuse supported configuration boundaries; do not accept raw attribute data. A saved product may become unavailable. Adding to the actual cart must validate the current selection. | Duplicate/invalid variant IDs, unsupported controls, quantities and changed variants. |
| Copy to cart | BonakMarket.Modules/BonakMarket.StorefrontApi/Services/CartFacade.cs (AddAsync, API boundary only); BonakMarket.Core/Checkout/Cart/Services/IShoppingCartService.cs (AddToCartAsync); BonakMarket.Core/Checkout/Cart/Services/ShoppingCartService.cs | Core-owned capability with a thin API adapter to the native cart pipeline; list remains unchanged after copy. Do not call TransferAsync, which can remove a native wishlist source according to settings. Return native cart warnings and current state. | Valid item, stock or quantity failure, permissions, no list deletion, no silent duplicate on client retry. |
| Authorization and paging | BonakMarket.Modules/BonakMarket.StorefrontApi/Controllers/StorefrontController.cs; Security/StorefrontRequestContext.cs; Controllers/WishlistController.cs; Queries/NativePaging.cs; Models/PageRequest.cs | Reuse verified request scope and both storefront/native Wishlist permissions; require both cart permissions for copy. Apply ownership on every query and mutation, stable paging, and no client-supplied owner or store. | Guest and cross-customer/store access, missing permissions, 404 for inaccessible IDs, stable bounded paging. |
| Persistence | BonakMarket.Modules/BonakMarket.StorefrontApi/Startup.cs (module model assembly); Domain/GuestCartToken.cs; Migrations/20261127163000_GuestCart.cs | Proposed smallest Core-owned relational extension; explicit approval required before changing Core or schema. Use FluentMigrator, not EF migrations. | Relational constraints, upgrade, customer/store cleanup, concurrent requests, real SQL Server translation. |

No dedicated named-list implementation was identified in the inspected develop tree, including ERP modules. The existing native Wishlist is the closest functionality, but it does not provide named list ownership.

## Proposed Core persistence (approval required)

- ShoppingList: Id, CustomerId, StoreId, Name, NormalizedName, CreatedOnUtc, UpdatedOnUtc.
- ShoppingListItem: Id, SavedListId, ProductId, Quantity, canonical supported variant selection, CreatedOnUtc, UpdatedOnUtc.
- Add a unique owner/store/normalized-name index and a unique list/product/canonical-selection key; enforce list ownership, bounded names and quantities, and cascading list-item deletion.
- Define customer/store deletion cleanup explicitly; do not cascade product deletion into unrelated carts or orders. Retain an unavailable item only while it can be safely displayed as an owned reference without catalog metadata.
- Specify provider-compatible indexing and canonicalization before writing migration; test races at the database boundary. Do not rely on a pre-insert existence check alone.

## Proposed additive endpoints

Prefix: /api/storefront/v1/saved-lists. These are new endpoints, not changes to existing contracts.

| Method | Path | Purpose |
| --- | --- | --- |
| GET | / | Page list summaries, including itemCount. |
| POST | / | Create a list with a trimmed name. |
| GET | /{listId} | Return list details and bounded item page. |
| PUT | /{listId} | Rename list. |
| DELETE | /{listId} | Delete list and its own items. |
| POST | /{listId}/items | Add or explicitly set a product selection and quantity. |
| PUT | /{listId}/items/{itemId} | Change quantity. |
| DELETE | /{listId}/items/{itemId} | Remove the owned item. |
| POST | /{listId}/items/{itemId}/cart | Copy through the native cart pipeline, return cart state. |

Proposed defaults: name max 100 characters; at most 50 lists and 200 items per list; use existing quantity and paging limits. Names are unique within a customer/store after normalization; adding an identical selection to the same list sets the requested quantity rather than incrementing it, so a replay does not duplicate the entry. A product can exist independently in multiple lists. Copy to cart follows native add semantics and is not retry-safe; reload cart after an ambiguous response. Do not change the default wishlist or automatically move any items.

## Implementation and review gates

1. Obtain explicit approval for Core and schema changes under root AGENTS.md.
2. Commit Core entities and FluentMigrator schema together with model configuration and relational constraints. Review ownership, cleanup, uniqueness, migration consistency, and rollback policy before committing.
3. Commit Core persistence/domain service and additive StorefrontApi adapter with one type per file. Reuse native selection, catalog, permission and cart services; avoid redundant interfaces and calculations.
4. Commit focused contract, security, validation and relational test coverage. Verify no existing DTO, route or behavior changed. Document frontend integration and rollout prerequisites.
5. Review each pending diff as a reviewer before creating its commit; fix findings first. Follow OOP/SOLID/DRY/KISS, native-first reuse, English code, and repository line-ending conventions. Record verification failures rather than masking them.

Build and test execution are intentionally deferred to the developer. Before merge, run targeted tests and actual SQL Server integration; this document does not claim that any feature code has been implemented or verified.
