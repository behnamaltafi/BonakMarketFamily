# Customer feedback — phase 6 implementation notes

Approved scope: Core messaging domain and persistence, native Admin UI, Storefront delivery adapter.
No product-review change, no contact-form change, no changes to order/payment behavior.
No new attachment storage, live chat, SLA or assignment workflow.

| Requirement | Native source / symbol | Reuse decision / gap | Verification |
|---|---|---|---|
| Private two-way tickets | Web/Controllers/HomeController.cs ContactUsSend; Core/Platform/Identity/Domain/CustomerContent.cs; Core/Catalog/Products/Domain/ProductReview.cs | New Core messaging aggregate: contact form is email-only and product reviews are public moderated content; neither owns a private conversation. | Ticket and first message atomic; both parties reply; closed rejects reply. |
| Ownership | Core/Platform/Messaging/Services/CustomerNotificationQueries.cs EligibleCustomers; Core order CustomerId/StoreId | Reuse registered-customer eligibility and native order ownership; explicit current-store scope. | Cross-customer and cross-store denial, other customer's order rejected. |
| State | CustomerFeedbackPolicy | Initial PendingAdmin (no redundant Open); staff reply PendingCustomer; customer reply PendingAdmin; either closes or reopens; revision prevents duplicate stale writes. | State and concurrency tests. |
| Admin | Web/Areas/Admin/Controllers/ProductReviewController.cs; Web.Common/Controllers/AdminController.cs; Core/Platform/Identity/Permissions.Customer.cs | Native admin area, permission tree and antiforgery; distinct read/update grants. | Permission, impersonation, store scope and CSRF integration. |
| Privacy | Core/Platform/Identity/Services/GdprTool.cs | Export owned conversation without staff IDs; delete owned tickets and clear staff sender IDs during anonymization. | Export and anonymization including retained staff replies. |
| Notification | Core/Platform/Messaging/Domain/CustomerNotification.cs; CustomerNotificationQueries.Owned; NotificationsController | Existing inbox is order-only, requires a live owned order and existing response contract. Do not fabricate an order or break existing JSON. Deferred pending compatible notification extension. | Existing order notification regressions and feedback-specific notification integration needed. |

Core owns the tables and lifecycle; Web and Storefront depend on Core, not each other.
Use plain text with output encoding. No arbitrary HTML or public attachments.
OrderId is a historical reference, validated at creation; no new cascading dependency on order deletion.
Create uses a client UUID scoped to customer/store; same payload returns original ticket, different payload conflicts.
Mutations use the last observed revision; on conflict reload before retrying.
Core migration uses FluentMigrator; no migration execution. Draft only until real SQL Server, privacy, authorization, paging, build and test verification pass.


## API
All routes are authenticated and scoped to the current store/customer. JSON plain text (render as text, never HTML).
- GET /api/storefront/v1/me/feedbacks?status=1&orderId=37&page=1&pageSize=20
- POST /api/storefront/v1/me/feedbacks: requestKey (UUID), subject, type (1–6), optional orderId, message. 201 ticket summary.
- GET /api/storefront/v1/me/feedbacks/{id}?page=1&pageSize=20: ticket plus ascending-ID message page.
- POST /api/storefront/v1/me/feedbacks/{id}/messages: revision, message; returns updated header.
- POST /api/storefront/v1/me/feedbacks/{id}/close or /reopen: revision; returns updated header.
- Status codes: 1 PendingAdmin, 2 PendingCustomer, 3 Closed. Type codes: 1 Suggestion, 2 Complaint, 3 OrderIssue, 4 PaymentIssue, 5 DeliveryIssue, 6 General.
- 404 for inaccessible ticket/order; 409 for stale revision or closed thread; 422 for invalid domain input. Reload after 409; do not blindly retry replies with a newer revision.

## Admin
Customers > Customer feedback (/admin/CustomerFeedback/List). Current store only. Filter by customer ID, order ID, status. Read and update permissions are separate. No impersonation. Staff IDs only in admin, never in the mobile DTO. Existing installations must verify that the Storefront permission provider has installed storefront.feedback; do not grant it to guests.

## Remaining verification / release gates
The serializable write transaction and EF revision protect state and reply atomically; confirm SQL Server lock/deadlock handling, simultaneous replay and account anonymization with actual provider tests. Verify fresh install and upgrade permission provisioning and locale resources, actual Razor compilation and admin store selection. No build/test/migration run in this session. Notification integration is not implemented: existing inbox depends on an order and changing its established contract requires a separately reviewed compatible design. No attachments; messages and subject are plain text. This is a draft implementation, not release-ready.
