# Customer API foundation — mobile contract

Scope: canonical /api/identity/v1 and /api/storefront/v1 MVC actions and invalid customer bearer responses.
The shared customer result filter is registered by Identity (a required dependency of StorefrontApi).
No Core, native storefront MVC, OData, or database migration changes.

## Errors
Canonical MVC errors return application/problem+json, with status, stable code, title (equal to code), localized message and traceId. Persian is the default; send Accept-Language: en for English. Use code for decisions, message for display and fieldErrors for form validation. The legacy errors dictionary is no longer emitted by either module. Native business extensions such as warnings, blockers, conflicts and retryAfter remain available when applicable. An example:
```json
{"status":400,"title":"validation_failed","code":"validation_failed","message":"اطلاعات وارد شده معتبر نیست.","traceId":"...","fieldErrors":[{"field":"firstName","code":"required","message":"وارد کردن این فیلد الزامی است."}]}
```
Both OpenAPI documents use the same schema builder. Only documented operational extension keys are returned; raw instance paths, custom diagnostic types, and unknown extensions are not forwarded. If a caller supplied detail, its public value is the canonical localized message, not raw diagnostic or native free text. Use message for display and preserve warnings, blockers, conflicts, sessionId and retryAfter when applicable.

This is a breaking change for clients reading errors or relying on free-text titles; update both Identity and Storefront consumers before release. Field errors are optional; a field of $ indicates a form-wide error.
Successful canonical DTO responses use camelCase; non-canonical MVC and integration routes retain their own contracts.
The filter handles MVC action and short-circuit results; unhandled exceptions, unmatched routes and reverse-proxy
errors are outside this contract until their runtime behavior is verified. Do not retry mutations automatically.
On a 401 from an access-token request, coordinate refresh once; on invalid_refresh_token return to login.

## Identity JSON casing migration (P2)

Identity v1 and Storefront v1 now use camelCase JSON DTO responses. Identity accepts both PascalCase and camelCase request bodies; use camelCase for new clients. Existing Identity response names such as AccessToken, ProfileRequired, FirstName, Items and StateProvinceId become accessToken, profileRequired, firstName, items and stateProvinceId. Refresh already uses camelCase and is unchanged. The change covers nested DTOs, OTP, profile, phone security, guilds, addresses and public locations.

This is a breaking response-casing change for existing PascalCase consumers. Update their response mappings and regenerate any existing client types from the updated Identity Swagger before deploying. Coordinate the frontend and backend release; do not emit duplicate PascalCase/camelCase fields. Preserve response values, null omission, dictionary keys, HTTP statuses, routes, tokens and localization. The fieldErrors array uses canonical camelCase paths; header names stay as documented. MVC, admin and OData keep native formatting. No new SDK or generator is part of this change.

## Saved-list notifications

The existing saved-list notification preferences endpoints use backInStock, priceDrop and discount (all three required on PUT). In-app alerts require both administrator policy and customer list opt-in. The existing notifications feed adds shopping_list_back_in_stock, shopping_list_price_drop and shopping_list_discount types and optional camelCase productId, shoppingListId and shoppingListItemId; orderId is null for product/list events. First observations are silent; processing is asynchronous. All API errors follow the same canonical ProblemDetails contract above. No new routes or separate error handler.

## Pagination
Paged canonical responses have items, page, pageSize, totalCount, totalPages, hasNextPage, hasPreviousPage.
Page starts at 1; maximum page is 10000, page size 1–100. Address default remains 50; Storefront default remains 20.
Reference lookup lists (e.g. active guilds, address settings) are intentionally not paged.

## Validation
Run CustomerApiFoundationTests, SwaggerContractTests, StorefrontContractTests and CustomerOnboardingContractTests.
Verify runtime error media types and response schema, authorization/CSRF short-circuit, aliases, and OData isolation.
No build or test execution is implied by the source commit.
