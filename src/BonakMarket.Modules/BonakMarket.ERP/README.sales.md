# ERP sales, treasury and distribution reads

Phase 1: company-routed standalone reads. See [sales writes](README.sales-writes.md) for phase 2 explicit commands. Configure the relevant enabled routes under ERP Integration / Operations. The existing connection settings, endpoint allowlist, authentication, bounded HTTP transport and OData paging are reused. Preview returns only status/count, including direct connection preview; no customer, financial or distribution data is exposed by admin preview. No new public endpoint, schedule, persistence, dependency or schema change.

| Route | Varanegar entity | Optional exact filter | Document page |
|---|---|---|---|
| Orders | ThirdPartyOrderItemFullOData | OrderId | 59 |
| Invoices | ThirdPartySaleHistoryOData | OrderRef | 30 |
| InvoiceDetails | ThirdPartySaleDetailHistoryOData | SaleId | 12 |
| ReturnedInvoices | ThirdPartyRetSaleDetailHistoryOData | SaleNo | 14 |
| Receipts | ThirdPartyReceiptHistoryOData | ReceiptId | 38 |
| Settlements | ThirdPartySettlementOData | SaleId | 32 |
| Distributions | ThirdPartyDistributionOData | SaleRef | 53 |

Orders are item rows, not unique order headers. GetCustomerOrdersAsync uses CustRef; GetOrdersAsync with orderId is the paged FindOrder operation. Orders/invoices/distributions omit cancelled records; a missing result does not prove a cancellation or failed submission. Receipt and distribution rows can repeat a document ID; their documented keys are not guaranteed to be unique. Offset paging is not snapshot consistent. Do not treat a page as an authoritative complete ledger. All monetary values remain raw; do not infer IRR/IRT from catalog configuration. Confirm the deployed schema and field types before live use.

The typed service is only for trusted server scopes; caller resolves company and external identity from authorized native context. No automatic writes, price application, financial calculations or checkout coupling. No actual ERP requests were issued.

## Native reuse audit
| Requirement | Existing source | Decision | Verification |
|---|---|---|---|
| Company routing | Services/ErpOperationRouter.cs; ErpProviderResolver.cs | Extend existing capability list, no second route store | Enabled route and provider resolution |
| Read transport | Providers/Varanegar/VaranegarODataClient.cs; Infrastructure/ErpHttpClient.cs | Reuse paging and auth, restrict new feeds to same entity path on pagination | Filter, bounded page, cross-path rejection |
| Admin | Controllers/ErpController.cs; Services/ErpCatalogService.cs; Views/Erp/Operations.cshtml | Existing route selector and count-only preview, localized labels | Permissions and no PII output |
| Financial records | Varanegar PDF sections 4,5,13,14,18,29,35 | Read-only typed projections, no parallel business calculations | Mock fixtures then live read-only contract verification |

Reviewed AGENTS.md, modularity-and-providers.md, native-reuse-audit.md, security.md, current ERP source and Messaging README. Existing messaging handlers prohibit nontransactional HTTP side effects; no Outbox/Inbox integration added here.

## Merge gates
Build and targeted ERP tests; verify OData entity paths, case, response shapes, filters and stable paging against a disposable or read-only ERP connection. Review permissions and admin previews. Build and tests were not run in the editing environment.
