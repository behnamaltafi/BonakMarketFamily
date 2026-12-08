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
