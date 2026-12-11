# Custom modules refactoring v2 — progress

## Baseline and constraints

- Baseline: develop @ 82032b033409fc6264df3ac1f6aaa57d0f149504; fresh branch, no reuse of the abandoned PR #42 changes.
- Scope, in order: StorefrontApi, Identity, PaymentGateway, ERP, Messaging, MultiSms, delivery scheduling, customer geography, currency, Persian normalization, localization, cross-module final review.
- Within each scope: architecture, file organization, OOP/SOLID, duplication, complexity, overengineering, .NET practices, performance/security, regression.
- User instruction (2026-12-11): do not check for SDK/build/test availability or run build/tests during refactoring. The user will perform build and test at the end. Continue static verification, record unexecuted validation, and do not claim runtime compatibility.
- Preserve HTTP contract, status/error semantics, permissions, features, business rules and storage schema. Ask before any contract or schema change. No migration, production or inherited module edits.
- AGENTS.md and dev-docs are authoritative. No new dependencies.

## StorefrontApi — architecture review (in progress)

Inspected the module manifest, csproj, Startup, models inventory, controllers/services/queries/security inventory, CheckoutSessionsController, CartFacade, ProductCatalogQueries, ProductCatalogMapper, NativePaging, StorefrontScope, StorefrontController and StorefrontJsonResponseAttribute on the baseline. Read AGENTS.md and dev-docs/framework/web-api/{native-reuse-audit,storefront-api,storefront-contract-consistency}.md. Further source and test tracing remains necessary before logic changes.

| Severity | Finding | Decision |
|---|---|---|
| High | CheckoutSessionsController: 618 lines, 20 constructor parameters, draft/review/placement/recovery and HTTP concerns. | Review extraction boundaries and existing tests before any behavior-sensitive edit; preserve transaction and idempotency guarantees. |
| Medium | 13 grouped/misnamed model files contain 109 independent types. | Move declarations verbatim to matching files, retaining namespace, access, attributes, nullable context and docs. |
| Medium | ProductCatalogQueries: 333 lines, includes catalog search, scope, price ranking and facets. | Review responsibilities and relational SQL behavior before changing queries. |
| Medium | ProductCatalogMapper has broad dependencies and a multi-flag mapping method. | Review real callers and native pricing/media integration before simplification. |

### Native reuse audit for the first organizational change

| Requirement | Source/symbol inspected | Decision / gap | Verification |
|---|---|---|---|
| Preserve public DTOs and validation | StorefrontApi/Models grouped files; StorefrontController; StorefrontJsonResponseAttribute | Move only declarations, no new models or wire changes; retain nullable contexts and validation. | Exact source declaration comparison (nonblank lines, excluding file directives); compare generated Swagger and actual HTTP later. |
| Preserve catalog scope and paging | StorefrontScope.Products/Categories/Brands; ProductCatalogQueries; NativePaging.PageAsync | Leave strict scope and native ToPagedList adapter untouched. | Existing search/list filter and SQL tests pending. |
| Preserve native cart and checkout | CartFacade.AddAsync, UpdateAsync; CheckoutSessionsController; IShoppingCartService, IOrderProcessingService | No cart/checkout logic changed. Deeper native implementation audit required before extraction. | Existing cart, checkout and placement regression tests pending. |
| Preserve pricing, authorization and JSON | ProductCatalogMapper, StorefrontController, StorefrontJsonResponseAttribute | Leave native calculation and scoped transport unchanged. | SwaggerContractTests and runtime checks pending. |

## StorefrontApi — code organization, batch 1

- 109 independent model types moved from 13 files into matching files under Models/. All type declarations, XML comments, validation attributes, values, methods, namespace and per-type nullable context preserved. Known unnecessary copied imports omitted. New files use CRLF.
- Removed old grouped files only after verifying all nonblank declaration-body lines match the relocated declarations in order. No change to endpoints, controllers, registration, business logic or persistence.
- Source-only validation: all destination names are unique and did not previously exist; declaration text comparison passed for every group.
- Build, tests, generated Swagger comparison, runtime and git ls-files --eol are NOT run: editing runtime has no dotnet SDK or direct git network access. Do not mark this batch verified or merge until validation succeeds.
- No known API approval requests in this batch; no confirmed runtime bugs fixed. Existing behavior and wire equivalence remain unverified at runtime.
- Next: finish architecture/source/test audit; verify this batch with build/tests before further behavior-sensitive refactoring. Inspect remaining independent types outside Models; preserve private nested types unless a safe separation is established.

### Model relocation inventory

- CartStateModels.cs: CartVariantDto, CartLinePricingDto, CartLineActionsDto, CartLineDto, CartSummaryDto, CartGiftCardDto, CartCheckoutDto, CartStateDto, WishlistStateDto, CartTransferDto
- CheckoutConfirmationModels.cs: PrepareCheckoutReviewRequest, CheckoutReviewPreparedDto, CheckoutReviewDto, ConfirmCheckoutRequest, CheckoutConfirmationDto
- CheckoutModels.cs: CheckoutReadinessDto, CheckoutShippingOptionDto, CheckoutPaymentMethodDto, OrderBrowserActionsDto, ReviewRequest, ReviewVoteRequest, ReviewResultDto, ReviewVoteDto, CustomerReviewDto
- CheckoutSessionModels.cs: CheckoutAddressesRequest, CheckoutShippingSelectionRequest, CheckoutPaymentSelectionRequest, CheckoutPaymentOptionDto, CheckoutSessionDto
- CustomerCommerceModels.cs: UseRewardPointsRequest, RewardPointDto, RewardPointsDto, StockSubscriptionDto
- GuestCartModels.cs: GuestCartCreatedDto, GuestCartConflictDto
- OrderCommerceModels.cs: ShipmentDto, ShipmentLineDto, ShipmentDetailDto, RecurringPaymentDto, ReturnCaseDto, ReturnCreatedDto, ReturnableItemDto, ReturnOptionsDto, ReturnRequest, ReturnQuantity, DownloadableItemDto, DownloadVersionDto, DownloadDetailsDto
- OrderDetailModels.cs: OrderStatusDto, OrderProductPreviewDto, OrderFinancialsDto, OrderAddressDto, OrderActionsDto, OrderPaymentStatusDto
- ProductDetailModels.cs: ProductDetailDto, ProductImageDto, ProductSpecificationDto, ProductDetailVariantDto, ProductDetailVariantValueDto, ProductPurchaseRulesDto, ProductCapabilitiesDto, ProductQuoteRequest, ProductQuotePricingDto, ProductQuoteDto
- ShareModels.cs: ShareRequest
- StorefrontExperienceModels.cs: StorefrontLanguageDto, StorefrontCurrencyDto, StorefrontFeaturesDto, StorefrontBootstrapDto, CustomerSummaryDto, TopicSummaryDto, TopicDetailDto, MyReviewDto, CatalogFacetValueDto, CatalogFacetsDto, SpecificationFacetDto, CatalogPriceRangeDto, CatalogAvailabilityDto
- StorefrontModels.cs: ProductDto, QuantityUnitDto, InstantSearchRequest, InstantSearchProductDto, InstantSearchDto, CategoryDto, BrandDto, OrderDto, OrderLineDto, OrderDetailDto, CouponRequest, CartTotalDto, CartItemDto, PriceDto, AddCartItem, UpdateCartItem, PageDto, PageRequest, CatalogSort, ProductFilterRequest, ProductSearchRequest, ProductFacetsRequest, CategorySearchRequest, BrandSearchRequest, OrderSearchRequest, VariantChoice
- CollectionSort.cs: NameSort, DateSort, ReviewSort, OrderSort, RewardPointSort

## Validation gates

Run dotnet build BonakMarket.sln -c Release, relevant Storefront contract/Swagger/catalog/cart/checkout tests, compare baseline and new generated OpenAPI (including nullability), and verify git ls-files --eol for all touched files. No schema or migrations. All other scopes and subsequent phases are pending.

## StorefrontApi — architecture / OOP, batch 2

- Read CheckoutDraftStore, CheckoutPlacementEvidenceStore, CheckoutAttempt, CheckoutOptions, checkout-sessions, offline-checkout-confirmation, order-placement-safety, native OrderProcessingService.PlaceOrder.cs, CheckoutSessionContractTests and OfflineCheckoutContractTests source. Existing docs describe historical stages; current target branch code is authoritative.
- High maintainability finding: controller owns durable attempt storage, serializable reservation and conditional rejection alongside HTTP orchestration. Extracted CheckoutAttemptStore as a scoped concrete service; no new interface or repository framework. Controller remains responsible for HTTP errors and native placement orchestration.
- Files: Controllers/CheckoutSessionsController.cs, Services/CheckoutAttemptStore.cs, Startup.cs, this progress document.
- Native reuse: existing GenericAttribute rows and customer/store/key scope, existing CheckoutPlacementEvidenceStore.StageAsync, native SmartDbContext serializable transaction and native OrderProcessingService.PlaceOrderAsync are reused unchanged. The global order GUID existence guard deliberately remains unscoped, whereas confirmation reads retain strict customer/store scope. Preserve the same serialization, no tracked flush on rejection, evidence timestamp inside the transaction, commit before placement, lock lifetime and CancellationToken.None after reservation. No new tables, configuration or provider flows.
- Static validation: HTTP action/route/permission/response declarations compare equal; CancellationToken.None count unchanged in controller; extracted query, predicate and transaction statements inspected; same scoped DI lifetime. Existing contract tests inspected, no test execution per user request. Build, runtime API/Swagger and SQL integration are deferred to the user. C# controller constructor DI dependency changed internally (evidence store replaced by attempt store); no HTTP contract approval required. Code search returned no constructor references, but repository-wide consumer verification is not exhaustive.
- Remaining: review checkout quote/review responsibility, other Storefront services, organization of remaining types, security/performance and regression. No new confirmed behavior bug fixed in this batch.

## StorefrontApi — architecture / OOP, batch 3

- Extracted CheckoutReviewService.GetAsync and internal CheckoutReviewResult from the checkout controller. The controller now maps the result to the original MVC Problem()/UnprocessableEntity() responses; the service is not coupled to MVC.
- Native reuse audit: CheckoutDraftStore.Read; CheckoutSessionState.NativeSelectionsMatch/RawCartFingerprint; CheckoutAddressChecks.AddressesCurrent; CheckoutDeliveryService.IsCompleteAsync/SelectedAsync; OfflineCheckoutEligibility.SupportsAsync (includes audited online providers); CheckoutOptions.QuoteShipping; IShoppingCartService.GetCartAsync; ValidatingCartEvent; IOrderProcessingService.ValidateOrderPlacementAsync; IOrderCalculationService.GetShoppingCartTotalAsync with UseRequestCache=false; OnlineCheckoutPolicy.IsValidAmount; StorefrontCurrencyDisplay.Review/AcceptedPrimaryTotal. Existing native services and provider checks retained, no new pricing engine or schema.
- The original sequence, short-circuit conditions, cancellation, quote currency, warning payload (including original IList), and error codes are preserved. For simple errors the original controller Problem factory is used; for native placement warnings the original raw ProblemDetails/422 result is used. No change to native placement, attempt reservation, locks, recovery, delivery or provider invocation.
- Reviewed CheckoutSessionContractTests, OfflineCheckoutContractTests, StorefrontCurrencyDisplayTests and OrderPlacementSafetyTests source. Regression gaps: end-to-end review/confirmation with native warning extensions, stale revisions and shipping changes, exact IRR/IRT quote, provider eligibility and real delivery reservation. Add focused regression cases where feasible in final review; do not change existing expectations. Build/test execution and environment checks deferred to user by explicit instruction.
- Static verification: reversing mechanical result/call adaptations recreates original review method verbatim; public HTTP action attributes/signatures and CancellationToken.None occurrences unchanged. Internal constructor wiring changes, new service is scoped. No contract approval required by inspected HTTP surface; runtime Swagger and DI remain unverified. Controller 577 -> 533 physical lines. No runtime bug silently fixed.
- Finding to follow up: shipping quote verification uses uniqueness in review/delivery but an Any predicate in SetPayment; do not normalize cardinality or change existing error semantics without reviewing intended business behavior. Historic checkout docs still describe older enable flags and offline-only support; current source includes online providers. No behavioral change made for either finding.
- Next: examine duplication in shipping predicates and session projection, review other independent types and catalog/cart service boundaries.

## StorefrontApi — duplication reduction, batch 4

- Consolidated six equivalent native shipping identity/rate comparisons across CheckoutSessionsController (SetShipping, DeliveryShippingCurrentAsync, SetPayment, PrepareReview), CheckoutReviewService and CheckoutSessionState.NativeSelectionsMatch into CheckoutOptions.MatchesSelectedShipping. Uses existing DTO plus native shipping fields; no new type, dependency or provider query.
- Native reuse: CheckoutOptions.QuoteShipping still uses IShippingService.CreateShippingOptionRequestAsync/GetShippingOptionsAsync and returns native rates; PrepareReview still uses the native ShippingOption returned by IShippingService; the existing native customer GenericAttributes selection remains authoritative. Currency conversion at the transport boundary remains unchanged. The new comparison only tests method ID, exact raw decimal rate and ordinal case-insensitive provider name; display metadata is not compared.
- Preserved distinct cardinality rules (Any for SetPayment; exactly one for review, delivery and preparation); selection lookup by ID/provider before observed-rate validation remains unchanged. The existing difference is tracked as a potential business inconsistency, not changed in this refactor.
- Static verification: six call sites inspected, HTTP action declarations and controller error-code sequence unchanged; no route, DTO, storage, calculation or transaction changes. Added six parameterized regression cases covering exact native identity/rate and provider comparison, including null provider. Existing tests not modified beyond addition. No build or test run per user instruction. Runtime compatibility remains unverified.
- Next: remaining Checkout session projection/controller orchestration, then catalog/cart code organization and duplication. All later scopes remain pending.

## StorefrontApi — checkout session projection and reconciliation, batch 5

- Moved final checkout session projection from controller into the existing scoped CheckoutSessionState.ToResponseAsync. Kept ToDto's base state calculation intact and kept MVC URL generation as a deferred callback (same route, fallback and invocation order); all twelve session response call sites now use the same service. No new class or DI registration needed. The existing state constructor receives three already scoped services; no dependency cycle identified in inspected sources.
- Consolidated seven duplicate unresolved-attempt predicates in CheckoutAttemptStore.RequiresReconciliationAsync. Preserve short-circuit order for matching session IDs, same unscoped native order GUID existence guard, customer/store-scoped response queries, and cancellation. The native serializable reservation and order placement remain unchanged.
- Native reuse: CheckoutSessionState.ToDto, CheckoutAttemptStore.ReadAsync/OrderExistsAsync, StorefrontScope.Orders, OfflineCheckoutEligibility.SupportsAsync, StorefrontCurrencyDisplay.Shipping and native MVC checkout route. Read existing checkout and delivery scheduling docs and relevant contract/Swagger/currency tests. No additional queries, new cache, tables, packages or provider changes.
- Static verification: twelve projection call sites, public HTTP signatures/attributes, error codes, CancellationToken.None count, recovery precedence and same-session reservation short circuit inspected. Existing base projection and tests remain unchanged. Internal state constructor expanded; repository-wide constructor consumer search not exhaustive. Runtime checks deferred to user; no build/test availability check or execution. Controller 528 -> 502 lines.
- Remaining: checkout controller still coordinates several actions; avoid splitting merely to meet line thresholds. Review catalog/cart files, independent types, remaining duplication, performance/security and final regression before moving to Identity.

## StorefrontApi — catalog and cart organization / duplication, batch 6

- Moved ProductDetailDto projection (including inherited summary fields, media, variants, purchase rules and capabilities) into existing ProductCatalogMapper.MapDetail. CatalogFacade.DetailAsync still owns loading and permission orchestration; no new dependencies or change to public facade constructor, query tracking/splitting, media filtering, price calculation, permissions or quote/cart rules. Static comparison restores original initializer verbatim except passing the same capability DTO as a parameter. Existing native Product entity/variant navigation and ProductSelection.SupportsControl are reused.
- Centralized three duplicate raw catalog ID validation predicates in ProductFilterRequest.HasInvalidIds. Preserved attributes, exact error messages, member names, iteration order, null/empty handling, raw size bound and normalization. ProductFacetsRequest still delegates through the existing search request. No query or filter semantics changed.
- Moved the independently declared public CartChange record from CartFacade.cs to Services/CartChange.cs with identical namespace and declaration; existing cart/wishlist controller responses and native IShoppingCartService calls untouched.
- Read product-detail-and-quote, storefront-contract-consistency, native catalog media and mapper source, CatalogFacade/CartFacade, CatalogController/CartController/WishlistController, ProductCatalogData, ProductSelection and relevant contract tests. CatalogFacade has an existing direct constructor test; retained constructor and signatures. Cart/quote queries use different tracking/split and validation semantics; do not merge them without provider-level evidence.
- Added source-only regression cases in ProductDetailContractTests and StorefrontSearchContractTests. Existing expectations unchanged. Static checks: moved mapper initializer, public facade/DTO methods and validation error statements compared. Build/tests not run or checked per user instruction. Runtime/SQL/Swagger validation remains pending; no contract or schema approvals requested.
- Remaining: ProductCatalogQueries search/facet responsibilities and remaining services/DTO organization; security/performance and cross-module boundaries; Identity next after StorefrontApi source review.

## StorefrontApi — query and cart readability, batch 7

- Extracted category/brand facets, specification facets, and catalog price range into private methods of ProductCatalogQueries. FacetsAsync continues to use SearchSourceAsync, the same distinct scoped product IDs, sequential native EF queries, existing bounds, stock filter and currency conversion. Category/brand labels are materialized from the same translation rows (in-memory projection now occurs before specification queries); the same language ID is passed to the specification query. No SQL expressions, paging, provider calls or data access count changed. No new services or DTOs for private query results.
- Extracted CartStateReader.ReadAmountsAsync and ReadVariantsAsync. Native subtotal, total, shipping and tax calculation calls, permission/invalid-line gates, credit-balance warning, request-cache options and variant materialization/ordering are retained. The cart/wishlist intentionally retain distinct quantity and pricing rules; no new cart engine or shared pricing formula. The original constructor and public/internal methods remain unchanged.
- Moved GuestCartMergeResult into an independent file in the same namespace, with identical declaration. Guest cart merge transactions, token security and cart invalidation unchanged.
- Native reuse: read AGENTS.md, storefront-api and native-reuse-audit docs, ProductCatalogQueries, CatalogLocalization, StorefrontScope, CartStateReader, CartSnapshotRevision, GuestCartService, CatalogQueries and existing StorefrontSearchContractTests, HomeCatalogSqlServerTests, StorefrontListFilterTests, StorefrontListFilterSqlServerTests and CartStateContractTests. Existing native search and pricing services remain authoritative; SQL query changes are not attempted without relational evidence. Existing cart-state.md path did not exist; relevant cart implementation and contract source inspected instead.
- Static verification: original extracted query and cart statements compare equal (except parameter substitution for snapshot.CanPrice and earlier pure label projection); public/internal signatures unchanged. No new API contracts or database changes. Build/tests not checked or executed per user instruction. Runtime SQL translation, Swagger and payment/checkout smoke tests remain pending. No measured performance improvement claimed.
- Next: security and performance source review, remaining top-level type organization and final StorefrontApi audit. Identity remains next module.
