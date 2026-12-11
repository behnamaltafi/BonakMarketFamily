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
