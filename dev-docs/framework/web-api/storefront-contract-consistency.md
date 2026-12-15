# Storefront contract consistency — phases 1 and 2

## Scope and compatibility

The Storefront v1 transport now explicitly emits camelCase JSON for successful MVC DTO results. This is a breaking change for clients relying on PascalCase responses. JSON request bodies now use a scoped native System.Text.Json input formatter with camelCase naming and case-insensitive property matching; legacy PascalCase is also accepted. Native converters, validation and error handling are retained. The formatter only applies to actions on controllers derived from StorefrontController (including customer payment actions). Do not change the global JSON formatter or the OData, Identity, and MVC contracts. Binary downloads, native error normalization and bodyless responses remain unchanged.

All Storefront timestamp DTO fields currently represent UTC instants, including session expiry. Unspecified SQL-materialized DateTime values are interpreted as UTC; local calendar dates are DateOnly and remain calendar dates. Wire status strings are preserved, not renamed. The OpenAPI schema enumerates the currently emitted fixed states. Consumers should still handle future values.

## Collection contracts

Existing pageable resource collections reuse PageRequest / SearchPageRequest / DatedSearchPageRequest and PageDto<T> with the native PageAsync adapter. The documented query names are camelCase: page (one-based, default 1), pageSize (default 20, max 100), search where supported. Existing filters, fixed rankings and sort capabilities are unchanged. The page response contract is items, page, pageSize, totalCount, totalPages, hasNextPage, hasPreviousPage.

Do not paginate finite checkout choices, cart/wishlist snapshot lines, delivery calendars, instant suggestions, administrator-curated recommendations or a single order's shipment aggregate merely for visual consistency. Recommendations retain their explicit limit. Reward points keep balance plus paged history. No new query engine or count query has been introduced. Payment history retains the existing shared paging contract. Additional search/filter/sort options belong to phase 3.

## Native reuse audit

| Requirement | Existing source | Decision | Verification |
| --- | --- | --- | --- |
| Customer JSON casing | StorefrontController and ASP.NET Core ObjectResult formatters | Scope the native input formatter to StorefrontController and the standard web output formatter to successful Storefront DTO results; no global serializer change | StorefrontJsonContractTests input formatter tests; SwaggerContractTests result filter test; real HTTP smoke test pending |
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

## Phases 5–6: monetary and cart mutation contracts

### Amount semantics

The existing Iranian currency contract (see ../content/iran-currency.md) remains authoritative. No new exchange rates, pricing engine, display currency flags or duplicate money objects are introduced.

| Surface | Denomination and price meaning |
| --- | --- |
| Product list, related, cross-sell and detail | Working currency; indicative native unit price at pricingQuantity. unitPrice, regularUnitPrice and unitDiscountAmount alias existing finalPrice, regularPrice and discountAmount. |
| Product quote, cart and wishlist | Working currency; unitPrice/regularUnitPrice are per sellable unit; lineTotal and lineDiscountAmount refer to selected quantity. Existing discountAmount is retained. |
| Catalog minPrice/maxPrice and facets | Working currency, pre-customer/tier discounts and tax catalog bounds; not a quote. |
| Cart summary and gift cards | Working currency; estimatedTotal is not a payable quote. Unknown or unauthorized prices remain null, not zero. |
| Checkout shipping and review | Working currency; server validates observed amounts/code and uses original primary amounts internally. |
| Order list, detail, payment status and financials | Stored historical customer currency and rate; currencyCode aliases customerCurrencyCode only when the converted total exists. Order line currency remains historical. |
| Gateway payment attempts | Original provider denomination, not working currency; never convert before initiating or reconciling payment. |
| Reward history | Linked owned order's historical currency; otherwise working currency. |

Catalog and quote already calculate in working currency through PriceCalculationService.CreateDefaultOptions. Cart calculations intentionally use primary currency through OrderCalculationService, then StorefrontCurrencyDisplay projects the amounts once. Do not run that conversion on already converted catalog/quote amounts. Frontend uses each returned currencyCode and the native bootstrap currency metadata; IRT is an internal code and may contain a tenth of a toman. Do not divide by ten or apply rounding again.

### Cart and wishlist

- Cart item, coupon, gift card, rewards and guest merge mutations retain the full CartStateDto response. Wishlist item mutations retain WishlistStateDto. Use returned revision, warnings and blockers to replace local state.
- Transfer returns both snapshots and sourceRemoved, reflecting whether the native configured move policy removed the original line. Successful native warnings follow the destination snapshot and the existing price-visibility rules.
- Reorder now returns HTTP 200 with CartStateDto instead of 204 (breaking change). Native ReOrderAsync remains the only mutation implementation. It can skip invalid items and does not report individual failures. Compare observed root product quantities with the quantities before reorder; reorder_quantity_incomplete indicates an observed shortage only, not a per-variant success/failure guarantee. No automatic retry or rollback is added. Reorder is not idempotent.
- GET /cart/items, /cart/total and /wishlist/items remain available but are deprecated in Storefront OpenAPI. Internal compact item reads are still used by cross-sell and reorder. No routes are deleted without a consumer audit.
- Legacy cart total uses the same full state projection, removing the separate native calculation path that could bypass the estimate's credit-balance and price-visibility guards. Wishlist explicitly uses the same native tax-display basis as cart. No change to native rounding or payment finalization.
- As with previous phases, new serialized display metadata may invalidate a pre-existing cart revision; use existing stale checkout handling.

### Native reuse audit — phases 5–6

| Requirement | Native source | Decision and verification |
| --- | --- | --- |
| Current catalog and quote amounts | Core/Catalog/Pricing/Services/PriceCalculationService.CreateDefaultOptions, CreateCalculatedPrice; CatalogFacade.QuoteAsync; ProductCatalogMapper.Price | Reuse already converted native amounts, add read-only transport aliases only; StorefrontCurrencyDisplayTests. |
| Cart amounts and tax | Core/Checkout/Orders/Services/OrderCalculationService.GetShoppingCartSubtotalAsync; StorefrontCurrencyDisplay; CartStateReader | Reuse primary-currency native calculations and single conversion; legacy estimate uses the existing full state guard; same tax basis for wishlist. Verify actual cart/credit behavior. |
| Historical and gateway denomination | OrderCurrencyDisplay, OrderDto/OrderFinancialsDto, StorefrontPaymentDto; iran-currency.md | Preserve recorded rate and gateway denomination; add historical currency alias and OpenAPI descriptions; OrderCurrencyDisplayTests. |
| Cart and wishlist writes | Core/Checkout/Cart/Services/ShoppingCartService.AddToCartAsync/UpdateCartItemAsync/CopyAsync; Web/Controllers/ShoppingCartController; CartFacade and CartAdjustments | Reuse native writes/settings; expose destination warnings and both snapshots; CartStateContractTests and transfer integration pending. |
| Reorder | Core/Checkout/Orders/Services/OrderProcessingService.ReOrderAsync; owned OrdersController and GuestCartMiddleware customer mutation lock | Native reorder plus read-only observed root quantity delta; no second engine. CartStateContractTests and integration including partial/bundle/variant outcomes pending. |
| Contract compatibility | StorefrontOperationFilter and StorefrontSchemaFilter | Retain legacy compact endpoints as deprecated, clarify unit and line amounts; reorder 204 to 200 is a documented change. SwaggerContractTests and generated client verification pending. |

Build and targeted tests have not been executed. Run existing currency, cart, checkout and guest merge tests, actual HTTP contract tests and SQL/provider integration before merge. No database or Core modifications.

## Phases 7–8: checkout recovery and order/payment contracts

### Canonical client workflow

Use the existing customer-scoped checkout session routes. The browser preflight routes checkout/start, checkout/readiness, checkout/shipping-options and checkout/payment-methods are deprecated in Storefront OpenAPI, not removed.

1. POST /checkout/sessions, then follow nextAction. Use GET /checkout/sessions/current or GET /checkout/sessions/{id} when recovering local state.
2. Select addresses, shipping method and optionally a delivery slot. Required delivery must be held before choosing payment. All mutation requests carry the current revision. Identical address/shipping/payment selections preserve the current revision and downstream selections. A selected delivery hold is not a payment authorization and has its own expiresAtUtc.
3. Choose payment, then follow nextAction. prepareReview and readReview identify eligible API placement paths; browserCheckout identifies native browser fallback. Eligibility is not a guaranteed quote or authorization. The existing provider release flags, native offline eligibility, SQL provider and price permissions are unchanged.
4. POST /checkout/sessions/{id}/review prepares native checkout and returns the new revision. GET /checkout/sessions/{id}/review must run separately for a fresh authoritative quote. Do not combine these requests: native calculation services cache within a request.
5. POST /checkout/sessions/{id}/confirm with the same stable UUID Idempotency-Key, accepted revision, currencyCode, payableTotal as expectedOrderTotal, cartFingerprint and acceptTerms. Recover ambiguous placement via GET /checkout/sessions/{id}/confirmation. The result distinguishes placed, rejected and requiresReconciliation. A placed order is not proof of payment.
6. If the order needs a released online payment provider, use POST /orders/{orderId}/payments with a separate stable attempt key. Persist the original key on the client for recovery, not the bank handoff token. A lost response must not trigger a new attempt key.
7. For an initial committed handoff only, use its method and exact formFields. Later payment GET/history/replayed start responses never replay it. Read GET /payments/{paymentId} and GET /orders/{id}/payment-status; native order status is authoritative. Never treat a redirect/callback or gateway attempt success alone as proof that the order was settled.

CheckoutSessionDto adds nextAction, reviewPrepared, canPrepareReview, canReadReview and confirmationSessionId. The original status, currentStep, revision, completedSteps, and other fields remain. canConfirm stays false on the session itself: only the fresh review can be confirmable. requiresBrowserSession signals actual ready-stage browser fallback, not an unconditional true or an early guarantee. nextAction takes priority over currentStep; recovery takes priority over new checkout. A recovery-required 409 contains sessionId for the owned attempt. Start refuses unresolved placement; Abandon requires the latest revision and refuses to release an unresolved attempt's hold. The existing durable placement evidence and payment coordinator remain authoritative; this change adds no retry or cancellation mechanism.

CheckoutConfirmationDto adds nextAction (pollConfirmation, viewOrder, restartCheckout). For a rejected result, explicitly abandon the current draft with its revision and create a fresh session. StorefrontPaymentDto adds nextAction (viewOrder, openHandoff, pollStatus, recoverStart, reviewOrder). recoverStart means use the original key only; if it is unavailable, inspect the owned attempt/order and seek reconciliation instead of blindly submitting a new key. Polling is read-only and does not perform verification/capture. reviewOrder is not permission to start a new bank attempt. Do not enable any provider or bypass release gates in this PR.

### Orders and returns

- OrderDto includes nullable scheduledDeliveryStartUtc, scheduledDeliveryEndUtc and scheduledDeliveryTimeZoneId from the persisted order, with no extra per-order lookup. Detail retains existing fields.
- Native order, order-payment, shipping and return status titles use ILocalizationService.GetLocalizedEnum with working language and native fallback. The numeric IDs and stable machine-readable codes remain distinct by domain. Use code for logic, not the localized title. Gateway attempt status and applicationStatus retain their separate public wire codes and are not native order payment status.
- ReturnCaseDto adds status, orderId and productId; absent/inaccessible order item metadata stays null. Pending return statusId=0 is now accepted. Owned item lookup and list paging remain scoped. Return creation returns HTTP 201 ReturnCreatedDto (orderId, returnIds, items, warnings) rather than an integer array. If a post-commit notification fails, return the committed result with return_notification_failed; do not ask the customer to resubmit. Existing native quantity/eligibility and serializable write checks remain.
- No changes to historical amounts, refund calculation, shipping capacity allocation, settlement, payment provider configuration or Core. Browser-based order payment retry capability remains distinct from online attempt initiation.

### Native reuse audit — phases 7–8

| Requirement | Existing source | Decision and verification |
| --- | --- | --- |
| Session flow and revision | CheckoutDraft, CheckoutDraftStore, CheckoutSessionState, CheckoutSessionsController, OfflineCheckoutEligibility | Reuse existing draft/locks/review and release gates; add next-action projection, no-op identical selections and guarded recovery/abandon. CheckoutSessionContractTests; real concurrent placement/recovery tests pending. |
| Delivery scheduling | CheckoutDeliveryService, native DeliverySlotService/DeliveryReservationService and persisted Order scheduled timestamps | Preserve capacity and hold lifecycle; prevent release while placement is unresolved. Existing delivery tests and HTTP integration pending. |
| Placement recovery | CheckoutAttempt and CheckoutPlacementEvidenceStore, native OrderGuid lookup | Reuse durable existing attempt and owned confirmation read; no automatic retry; retain unresolved holds. Verify response loss and crash recovery. |
| Payment recovery | PaymentGateway/StorefrontPaymentEndpoints, StorefrontPaymentQueries, OnlinePaymentHandoffProjection, native order payment state | Add client nextAction to persisted attempt projection; preserve original handoff rules and release gates. PaymentHandoffContractTests and StorefrontPaymentsContractTests; provider integration pending. |
| Status localization | Core/Platform/Localization/Services/ILocalizationService.GetLocalizedEnum; native OrderHelper and Admin OrderController | Localize existing enum status titles after query; stable codes and IDs preserved. OrderDetailsContractTests; actual Persian resource coverage pending. |
| Return results | ReturnCase and existing ReturnsController transaction/notification | Return typed committed result; pending ID 0 supported; post-commit notification warning. Verify owned joins, paging, concurrency and notification failure. |
| Contract compatibility | StorefrontOperationFilter/StorefrontSchemaFilter and SwaggerContractTests | Deprecate legacy browser preflight; document recovery actions, headers and return response. Abandon revision required and return create payload are breaking changes. |

The SDK and direct repository checkout are unavailable in this editing environment. Build and targeted tests have not run. Verify generated Swagger, HTTP error extensions, Persian status resources, SQL projections, checkout and payment recovery before merge; do not release or deploy this draft.

## Phases 9–10: documentation and release verification

StorefrontOperationDocumentation records the 87 operations from the supplied Swagger snapshot, including examples for all 19 operations with request bodies. Specific existing operation descriptions and security rules take precedence. StorefrontResponseExamples adds representative cart, paginated, quote, checkout, return and payment examples and deduplicates the existing error shape into StorefrontProblemDetails, scoped only to the Storefront document. Examples contain fictitious identifiers and values, not live credentials. Other responses retain their generated schemas. Binary downloads document the stored MIME type or HTTPS redirect; bodyless success responses do not advertise JSON. Stock subscription writes explicitly document 204.

### Native reuse audit

| Requirement | Existing source | Decision / verification |
| --- | --- | --- |
| Operation metadata | StorefrontOperationFilter, ApiExplorer | Extend existing filter with route-specific descriptions and example values; SwaggerContractTests checks generated route coverage. |
| Error shape | Identity CustomerApiProblemFilter and existing Storefront problem metadata | Reuse existing shape; deduplicate in the storefront document only; verify references, example and document isolation. |
| Downloads | DownloadsController.Open, FileDownload and License | Document actual native file/redirect responses, without changing file authorization or download counts. |
| Regression | SwaggerContractTests, existing collection, checkout, payment and currency tests | Add assertions for all operation summaries/descriptions, request examples, error component isolation, bodyless responses and downloads. No new runtime or CI dependencies. |

### Verification status and commands

Static inventory from supplied swagger.json: 87 operations, 19 request bodies; documented source contains 87 unique operation keys. The generated document coverage tests are committed but not executed. The editing environment has Node but no dotnet executable or local repository checkout; no build, test, generated Swagger export or TypeScript generation was performed. Jenkins reported error on prior head 264522f89a96c89e8bfc3356468094897ae94789; root cause has not been verified. Do not mark the PR ready until the following are successful.

From a checked-out branch with .NET 10 SDK:
```sh
dotnet build test/BonakMarket.Core.Tests/BonakMarket.Core.Tests.csproj
dotnet test test/BonakMarket.Core.Tests/BonakMarket.Core.Tests.csproj --no-build --filter 'FullyQualifiedName~SwaggerContractTests|FullyQualifiedName~Storefront|FullyQualifiedName~CartStateContractTests|FullyQualifiedName~CheckoutSessionContractTests|FullyQualifiedName~OrderDetailsContractTests|FullyQualifiedName~PaymentHandoffContractTests|FullyQualifiedName~OrderCurrencyDisplayTests'
```

Export the newly generated Storefront OpenAPI JSON from an isolated test deployment, not the previous production snapshot. Validate it and generate a temporary TypeScript client using the frontend team's existing generator and pinned toolchain; typecheck the generated client against representative product, cart, checkout and payment calls. Verify real HTTP response shapes, nullability, error extensions, payment and delivery recovery and SQL translation. Do not run migration or deploy to production solely for this review.

### Final status

Phases 1–9 have source changes committed; phase 10 has regression assertions and static review, but execution remains pending. Earlier changes require a real build and end-to-end verification, including all breaking changes listed in this document and PR. Keep PR draft; no merge or deployment.
