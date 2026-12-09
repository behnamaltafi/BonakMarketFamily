# Storefront contract consistency — phases 1 and 2

## Scope and compatibility

The Storefront v1 transport now explicitly emits camelCase JSON for successful MVC DTO results. This is a breaking change for clients relying on PascalCase responses. JSON input binding remains native. Do not change the global JSON formatter or the OData, Identity, and MVC contracts. Binary downloads, native error normalization and bodyless responses remain unchanged.

All Storefront timestamp DTO fields currently represent UTC instants, including session expiry. Unspecified SQL-materialized DateTime values are interpreted as UTC; local calendar dates are DateOnly and remain calendar dates. Wire status strings are preserved, not renamed. The OpenAPI schema enumerates the currently emitted fixed states. Consumers should still handle future values.

## Collection contracts

Existing pageable resource collections reuse PageRequest / SearchPageRequest / DatedSearchPageRequest and PageDto<T> with the native PageAsync adapter. The documented query names are camelCase: page (one-based, default 1), pageSize (default 20, max 100), search where supported. Existing filters, fixed rankings and sort capabilities are unchanged. The page response contract is items, page, pageSize, totalCount, totalPages, hasNextPage, hasPreviousPage.

Do not paginate finite checkout choices, cart/wishlist snapshot lines, delivery calendars, instant suggestions, administrator-curated recommendations or a single order's shipment aggregate merely for visual consistency. Recommendations retain their explicit limit. Reward points keep balance plus paged history. No new query engine or count query has been introduced. Payment history retains the existing shared paging contract. Additional search/filter/sort options belong to phase 3.

## Native reuse audit

| Requirement | Existing source | Decision | Verification |
| --- | --- | --- | --- |
| Customer JSON casing | StorefrontController and ASP.NET Core ObjectResult formatters | Scope the standard web JSON formatter to successful Storefront DTO results only; no global serializer change | SwaggerContractTests result filter test; real HTTP smoke test pending |
| Errors | Identity/Filters/CustomerApiProblemFilter.cs | Reuse shared normalization of ProblemDetails, stable code and traceId; no duplicate error filter | Existing customer API tests; guest middleware and real HTTP validation pending |
| UTC timestamps | OrderDto, CheckoutSessionState, checkout draft expiry, native SQL UTC fields, payment projections | Transport-only serialization; preserve historical values and explicit offsets semantically | Result filter test; DB-backed order/payment responses pending |
| OpenAPI metadata | StorefrontSwaggerConfiguration, StorefrontOperationFilter and existing ApiExplorer attributes | Scoped schema/operation filters; fix success statuses, required inputs and price-bound currency descriptions; preserve file endpoints | SwaggerContractTests, generated document smoke test pending |
| Fixed states | CheckoutSessionState, CheckoutSessionsController, ProductCatalogMapper, CartStateReader and payment projections | Document existing strings without changing runtime states | Generated schema tests; full wire contract tests pending |
| Paging | StorefrontModels.PageRequest/PageDto and Queries/NativePaging.PageAsync | Reuse existing native paging, shared default constants and response flags; keep bounded arrays | Generated schema/default tests, existing paging/SQL tests |
| Authorization and pricing | StorefrontAuthorizationFilter, ProductCatalogQueries, StorefrontCurrencyDisplay | No business logic, currency conversion, permissions, schema or persistence changes | Existing regression tests; no new DB access |

## Release gate

Run targeted SwaggerContractTests and existing storefront contract, authorization and paging tests, then compare generated OpenAPI and actual HTTP responses against the previous snapshot. Check required and nullable fields, JSON requests and responses, guest/JWT flows, payment handoff dictionary keys and file download responses. Confirm no change to Identity or integration Swagger. Nullable reference metadata on legacy DTOs and nullable referenced schemas requires additional verification; no speculative nullability annotations were added. No build, test, migration or deployment was executed in the editing environment.

## Phases 3–4: collection filters and product metadata

All new filters are optional and applied to the existing authorized SQL query before native paging. Default ordering and stable ID tie-breakers are retained.

| Collection | New inputs |
| --- | --- |
| products, products/facets, me/frequently-purchased | isFeatured, specificationOptionIds (repeat query parameter, maximum 50 raw IDs) |
| categories, brands | sort: Initial, NameAsc, NameDesc, DisplayOrderAsc, DisplayOrderDesc |
| orders | sort: Newest, Oldest, TotalAsc, TotalDesc; currencyCode, minTotal, maxTotal |
| returns | orderId, productId, sort: Newest, Oldest |
| products/{productId}/reviews, me/reviews | sort: Newest, Oldest, RatingAsc, RatingDesc, MostHelpful |
| downloads, stock-subscriptions, recurring-payments | sort: Newest, Oldest; stock-subscriptions additionally inStock |
| reward-points | sort: Newest, Oldest, PointsAsc, PointsDesc (current balance stays unfiltered) |
| pages | sort: Initial, NameAsc, NameDesc, DisplayOrderAsc, DisplayOrderDesc (native priority) |
| orders/{orderId}/payments | status (existing public status code), provider, search (public payment ID or provider), fromDateUtc, toDateUtc, sort: Newest, Oldest |

Order total sorting/filtering requires a single historical currencyCode and positive historical CurrencyRate. The SQL amount is OrderTotal * CurrencyRate, matching OrderCurrencyDisplay's Money.Exchange(rate). Bounds are inclusive, not current working currency or current exchange rate. Date intervals remain inclusive lower, exclusive upper. Stock filters use native catalog sellability (including permitted backorders), not raw warehouse count. Unknown or inaccessible catalog options do not match products.

Specification options use OR within the same native specification attribute and AND between different attributes. Only native AllowFiltering (mapping override, then attribute default) is used. Facets are conjunctive and return grouped localized specifications with option product counts; at most 50 options globally, with specificationsTruncated. Clear a selected filter to see alternatives. Product features use the same visible category/brand mappings as ProductDto.IsFeatured. No dynamic query language.

ProductDto retains Id and adds ProductId as an equal read-only alias for shared card consumers. Approved review count and average rating are available on list, related, cross-sell and frequently purchased cards as well as detail. Cart/wishlist lines and order previews/lines expose MediaFileId, ThumbnailUrl, LargeImageUrl, OriginalImageUrl using the existing CatalogMedia batch. Current product names are localized and visible products alone supply these fields. Order previews add current SKU; order lines retain the original SKU, historical amounts and currency. Name and ImageUrl on order lines alias CurrentProductName and CurrentImageUrl; missing or inaccessible products remain null. No current price is substituted into historical orders; previews are not payable line items. Existing compact instant suggestions and cart item ID endpoints remain unchanged. Changing cart display metadata can change cart revision on rollout; stale checkout drafts must use the existing restart workflow.

### Native reuse audit — phases 3–4

| Requirement | Native source | Decision and verification |
| --- | --- | --- |
| Specification filters | Core/Catalog/Attributes/Domain/ProductSpecificationAttribute.cs, SpecificationAttribute.cs, SpecificationAttributeOption.cs; ProductCatalogQueries.SearchSourceAsync/FacetsAsync | Reuse native filterability and relationships; shared scoped SQL group predicate and bounded grouped counts. StorefrontSearchContractTests; relational facet translation and actual provider integration pending. |
| Featured | ProductCatalogData.FeaturedProductIds and native ProductCategory/ProductManufacturer mappings | Reuse identical visible mapping predicate for filtering and cards; HomeCatalogSqlServerTests and live catalog verification pending. |
| Sorting and return filters | CatalogQueries, CommerceListQueries, native OrderItem, Topic, ProductReview, RewardPointsHistory | Explicit sort options and existing owned query scopes, no query engine. StorefrontListFilterTests and StorefrontListFilterSqlServerTests. |
| Historical totals | OrderCurrencyDisplay, Money.Exchange, Order.CurrencyRate/CustomerCurrencyCode | Filter/sort in SQL using the recorded rate; never cross currencies or use current rate. Translation and validation tests added; SQL precision/boundary checks pending. |
| Stock | ProductCatalogQueries.ApplyStockFilter, StorefrontScope.Products | Reuse visible sellability predicate, no new inventory authority. Verify real backorders and combination stock. |
| Payment history | PaymentGateway/Services/StorefrontPaymentQueries.OwnedAttempts, native ToPagedList, PaymentAttemptStatus | Extend only customer-facing payment read path; no PSP or write lifecycle changes. Generated Swagger checks; owned SQL filter and status translation tests pending. |
| Product metadata | ProductCatalogMapper, CatalogMedia.ProductImagesAsync, CatalogLocalization, native ApprovedTotalReviews/ApprovedRatingSum | Reuse native projections and batch media/localization; preserve cart selected price and historical order amounts. Swagger and contract tests; HTTP and performance verification pending. |

No changes to Core, OData, Identity, ERP, database schema, CI, or payment initiation. PaymentGateway scope is limited to the public history request and query. Build, targeted tests, SQL integration, and generated Swagger verification remain release gates. 
