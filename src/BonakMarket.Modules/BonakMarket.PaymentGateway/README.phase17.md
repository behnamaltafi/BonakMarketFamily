# Phase 17 — guarded native checkout placement

## Native reuse audit (target 9ddea11)

| Requirement | Native source | Decision | Verification |
| --- | --- | --- | --- |
| Payment choice | StorefrontApi/Services/CheckoutOptions, Core/Checkout/Payment/Service/PaymentService, IPaymentMethodFilter | Reuse native selection, activation and ACL; strict exact provider/module allowlist, storefront-only visibility, original credentials and IRR checks | Provider filter smoke, gate tests |
| Draft and placement | StorefrontApi/Controllers/CheckoutSessionsController, OfflineCheckoutEligibility, CheckoutPlacementEvidenceStore | Reuse the same review, fingerprint, reservation, native placement and confirmation. Independent operator switch; keep existing offline restrictions. No parallel checkout. | Native checkout regression, stale quote tests |
| Final denomination | Core/Checkout/Payment/Domain/ProcessPaymentRequest, OrderProcessingService.PlaceOrder.ApplyPricingData | Minimal opt-in currency precondition in native transaction, compares actual calculated Money denomination; existing callers unchanged | OrderPlacementSafetyTests, native SQL |
| Payment processing | PaymentMethodBase and existing provider implementations | Common pending-only placement adapter; validate persisted quote and authenticated scope; never send a bank request inside order placement or support browser repost | Provider hard-block and host integration |
| Release | OnlineCheckoutPolicy | Source-level release decision remains false for every provider, regardless of app configuration or native enablement | Tests assert configuration cannot bypass |

No new table, migration, fee logic or alternate checkout. Existing offline
configuration remains independent. Once phase 16 and 19 prove the PSP and native
settlement contract, the released provider may be enabled using
StorefrontApi:EnableOnlineCheckout=true plus native provider activation. This
setting is deliberately ineffective now. Finalized native placement returns the
existing confirmation DTO; bank handoff is a separate owned payment start after
the order commits. No bank calls are made in placement. The minimal Core change
adds only an optional precondition and does not change order schemas.
Build and tests are not executed in this editing environment.
